using System.Collections.Concurrent;
using ErabliereApi.Depot.Sql;
using ErabliereApi.Donnees;
using ErabliereApi.Extensions;
using ErabliereApi.Services.Notifications;
using ErabliereApi.Services.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Options;

namespace ErabliereApi.Authorization.Customers;

/// <summary>
/// Lorsqu'un utilisateur est authentifier avec un jeton Bearer, il faut assurer
/// que l'utilisateur existe en BD afin de faire fonctionner le modèle de propriété
/// (ownership) des données.
/// </summary>
public class EnsureCustomerExist : IMiddleware
{
    /// <inheritdoc />
    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        var logger = context.RequestServices.GetRequiredService<ILogger<EnsureCustomerExist>>();

        if (context.User?.Identity?.IsAuthenticated == true)
        {
            using var scope = context.RequestServices.CreateScope();

            var uniqueName = UsersUtils.GetUniqueName(scope, context.User);

            if (uniqueName == null)
            {
                throw new InvalidOperationException("User is authenticated but no unique name was found");
            }

            var config = context.RequestServices.GetRequiredService<IConfiguration>();

            if (uniqueName == "" && config.IsSupabaseAuth())
            {
                logger.LogWarning("Jeton Supabase refusé : il ne contient pas de courriel");

                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                context.Response.Headers.WWWAuthenticate = "Bearer";
                await context.Response.WriteAsync("Un compte avec un courriel est requis.", context.RequestAborted);
                return;
            }

            if (uniqueName == "")
            {
                throw new InvalidOperationException("User is authenticated but unique name is empty");
            }

            var cache = context.RequestServices.GetRequiredService<IDistributedCache>();

            var customer = await cache.GetAsync<Customer>($"Customer_{uniqueName}", context.RequestAborted);

            try
            {
                // Une entrée de cache antérieure au passage à Supabase doit repasser par la BD
                // pour que le Customer y soit rattaché.
                if (customer == null ||
                    (config.IsSupabaseAuth() && !customer.AccountType.Contains(FournisseurAuthentificationExtension.Supabase, StringComparison.OrdinalIgnoreCase)))
                {
                    await HandleCaseCustomerNotInCache(context, uniqueName, cache, logger);
                }
                else
                {
                    await HandleCaseCustomerIsInCache(context, uniqueName, cache, customer, logger);
                }
            }
            catch (RattachementRefuseException ex)
            {
                context.Response.StatusCode = ex.StatusCode;
                await context.Response.WriteAsync(ex.Message, context.RequestAborted);
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error while ensuring customer {Customer} exists", uniqueName);
                throw new InvalidOperationException("Error while ensuring customer exists", ex);
            }


            var customerAcceptTerms = await EnsureCustomerAcceptTermes(context, uniqueName, cache, logger);

            if (!customerAcceptTerms)
            {
                // Write an unauthorized response if the customer has not accepted terms
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsync("You must accept the terms of service before proceeding.");
                return;
            }
        }
        else
        {
            logger.LogInformation("User is not authenticated");
        }

        await next(context);
    }

    private readonly string[] termeRestrictionVerbes = ["POST", "PUT", "DELETE", "PATCH"];

    private async ValueTask<bool> EnsureCustomerAcceptTermes(HttpContext context, string uniqueName, IDistributedCache cache, ILogger<EnsureCustomerExist> logger)
    {
        if (context.Request.Path.Equals("/Customers/me/accept-terms", StringComparison.OrdinalIgnoreCase))
        {
            logger.LogDebug("User is accepting termes, skipping terms check for customer {Customer}", uniqueName);
            return true;
        }
        else if (!termeRestrictionVerbes.Contains(context.Request.Method, StringComparer.OrdinalIgnoreCase))
        {
            logger.LogDebug("Request method is not GET, skipping terms check for customer {Customer}", uniqueName);
            return true;
        }

        var customer = await cache.GetAsync<Customer>($"Customer_{uniqueName}", context.RequestAborted);

        if (customer == null)
        {
            logger.LogWarning("Customer {Customer} was not found in cache", uniqueName);
        }

        if (customer != null && customer.AcceptTermsAt == null)
        {
            logger.LogInformation("Customer {Customer} has not accepted terms", uniqueName);

            return false;
        }

        return true;
    }

    private static async Task HandleCaseCustomerIsInCache(HttpContext context, string uniqueName, IDistributedCache cache, Customer customer, ILogger<EnsureCustomerExist> logger)
    {
        logger.LogDebug("Customer {Customer} was found in cache", customer);

        if (ShouldUpdateLastAccessTime(customer, logger, out var userTime))
        {
            var dbContext = context.RequestServices.GetRequiredService<ErabliereDbContext>();

            var dbCustomer = await dbContext.Customers.FirstOrDefaultAsync(c => c.UniqueName == uniqueName, context.RequestAborted);

            if (dbCustomer != null)
            {
                dbCustomer.LastAccessTime = userTime;

                await dbContext.TrySaveChangesAsync(context.RequestAborted, logger);

                await cache.SetAsync($"Customer_{uniqueName}", dbCustomer, context.RequestAborted);
            }
            else
            {
                logger.LogCritical("Customer {Customer} was not found in database after it was found in cache", uniqueName);
            }
        }
        else
        {
            logger.LogInformation("Customer {Customer} lastAccessTime is today ({Date}) and was in cache", customer.UniqueName, customer.LastAccessTime);
        }
    }

    private static ConcurrentDictionary<string, SemaphoreSlim> _customerLocks = new();

    private static async Task HandleCaseCustomerNotInCache(HttpContext context, string uniqueName, IDistributedCache cache, ILogger<EnsureCustomerExist> logger)
    {
        _customerLocks.TryAdd(uniqueName, new SemaphoreSlim(1, 1));

        var customerLock = _customerLocks[uniqueName];

        try
        {
            await customerLock.WaitAsync(context.RequestAborted);

            var dbContext = context.RequestServices.GetRequiredService<ErabliereDbContext>();

            var fournisseur = context.RequestServices.GetRequiredService<IConfiguration>().GetFournisseurAuthentification();
            var estSupabase = fournisseur == FournisseurAuthentificationExtension.Supabase;

            if (estSupabase)
            {
                await RattacherCustomerExistantAsync(context, uniqueName, cache, dbContext, logger);
            }

            if (!await dbContext.Customers.AnyAsync(c => c.UniqueName == uniqueName, context.RequestAborted))
            {
                // Cas spécial ou l'utilisateur aurait été créé précédement
                // et le uniqueName est vide. En mode Supabase, RattacherCustomerExistantAsync
                // a déjà traité ce cas en exigeant que le courriel corresponde.
                if (!estSupabase && await dbContext.Customers.AnyAsync(c => c.UniqueName == "", context.RequestAborted))
                {
                    await HandleSpecialCase(context, uniqueName, fournisseur, cache, dbContext, logger);
                }
                else
                {
                    var customerEntity = await dbContext.Customers.AddAsync(new Customer
                    {
                        Email = uniqueName,
                        UniqueName = uniqueName,
                        Name = context.User.FindFirst("name")?.Value ?? "",
                        AccountType = fournisseur
                    }, context.RequestAborted);

                    customerEntity.Entity.CreationTime = GetUserDateTimeOffSetNow(customerEntity.Entity, logger);
                    customerEntity.Entity.LastAccessTime = customerEntity.Entity.CreationTime;

                    await dbContext.SaveChangesAsync(context.RequestAborted);

                    var customer = customerEntity.Entity;

                    await cache.SetAsync($"Customer_{uniqueName}", customer, context.RequestAborted);

                    await TrySendWelcomeNotification(context, customer);
                }
            }
            else
            {
                var customer = await dbContext.Customers.FirstAsync(c => c.UniqueName == uniqueName, context.RequestAborted);

                if (ShouldUpdateLastAccessTime(customer, logger, out var userTime))
                {
                    customer.LastAccessTime = userTime;

                    await dbContext.TrySaveChangesAsync(context.RequestAborted, context.RequestServices.GetRequiredService<ILogger<EnsureCustomerExist>>());
                }
                else
                {
                    logger.LogInformation("User {Customer} was not in cache lastAccessTime is today ({Date})", customer.UniqueName, customer.LastAccessTime);
                }

                await cache.SetAsync($"Customer_{uniqueName}", customer, context.RequestAborted);
            }
        }
        finally {
            customerLock.Release();
            _customerLocks.TryRemove(uniqueName, out _);
        }
    }

    private static async Task TrySendWelcomeNotification(HttpContext context, Customer customer)
    {
        try
        {
            var _notificationService = context.RequestServices.GetRequiredService<NotificationService>();
            var _emailConfig = context.RequestServices.GetRequiredService<IOptions<EmailConfig>>().Value;

            await _notificationService.SendNotificationAsync(
                $"{customer.Name} bienvenue dans l'application ErabliereApi !",
                customer.Email,
                NotificationType.Email,
                context.RequestAborted
            );

            await _notificationService.SendNotificationAsync(
                $"Un nouveau client a été créé avec succès. {customer.UniqueName}",
                _emailConfig.Sender ?? throw new InvalidOperationException("Email sender is not configured"),
                NotificationType.Email,
                context.RequestAborted
            );
        }
        catch (Exception ex)
        {
            var logger = context.RequestServices.GetRequiredService<ILogger<EnsureCustomerExist>>();

            logger.LogError(ex, "Failed to send welcome notification to {Customer}", customer.UniqueName);
        }
    }

    private static DateTimeOffset GetUserDateTimeOffSetNow(Customer customer, ILogger<EnsureCustomerExist> logger)
    {
        if (!string.IsNullOrWhiteSpace(customer.TimeZone))
        {
            try
            {
                var timeZone = TimeZoneInfo.FindSystemTimeZoneById(customer.TimeZone);

                var userTime = TimeZoneInfo.ConvertTime(DateTimeOffset.Now, timeZone);

                return userTime;
            }
            catch (Exception e)
            {
                logger.LogError(e, "Error while converting time zone {TimeZone}", customer.TimeZone);
            }
        }

        return DateTimeOffset.Now;
    }

    /// <summary>
    /// Associe à l'utilisateur Supabase le Customer qui porte déjà son courriel, par exemple
    /// un compte créé avec AzureAD ou par Stripe.
    ///
    /// Le UniqueName est aligné sur le courriel en minuscules, car toutes les recherches et
    /// les clés de cache utilisent cette valeur, et la cache est sensible à la casse.
    /// </summary>
    private static async Task RattacherCustomerExistantAsync(HttpContext context, string courriel, IDistributedCache cache, ErabliereDbContext dbContext, ILogger<EnsureCustomerExist> logger)
    {
        var customer =
            await dbContext.Customers.FirstOrDefaultAsync(c => c.UniqueName.ToLower() == courriel, context.RequestAborted) ??
            await dbContext.Customers.FirstOrDefaultAsync(c => c.Email.ToLower() == courriel, context.RequestAborted);

        // Vérifié aussi avant une création : un Customer créé avec le courriel d'un autre
        // recevrait plus tard les accès donnés à ce courriel.
        if (customer == null || !customer.AccountType.Contains(FournisseurAuthentificationExtension.Supabase, StringComparison.OrdinalIgnoreCase))
        {
            await context.RequestServices.GetRequiredService<VerificationCourrielSupabase>()
                .ExigerConfirmationAsync(context.RequestAborted);
        }

        if (customer == null)
        {
            return;
        }

        var ancienUniqueName = customer.UniqueName;

        customer.UniqueName = courriel;
        AjouterFournisseur(customer, FournisseurAuthentificationExtension.Supabase);

        if (!dbContext.ChangeTracker.HasChanges())
        {
            return;
        }

        await dbContext.SaveChangesAsync(context.RequestAborted);

        await cache.RemoveAsync($"Customer_{ancienUniqueName}", context.RequestAborted);

        logger.LogInformation("Customer {CustomerId} rattaché à Supabase", customer.Id);
    }

    private static void AjouterFournisseur(Customer customer, string fournisseur)
    {
        if (!customer.AccountType.Contains(fournisseur, StringComparison.OrdinalIgnoreCase))
        {
            customer.AccountType = string.Concat(customer.AccountType, ',', fournisseur);
        }
    }

    private static async Task HandleSpecialCase(HttpContext context, string uniqueName, string fournisseur, IDistributedCache cache, ErabliereDbContext dbContext, ILogger<EnsureCustomerExist> logger)
    {
        var cust = await dbContext.Customers.SingleAsync(c => c.UniqueName == "", context.RequestAborted);

        cust.UniqueName = uniqueName;

        AjouterFournisseur(cust, fournisseur);

        var userTime = GetUserDateTimeOffSetNow(cust, logger);

        if (cust.LastAccessTime == null || cust.LastAccessTime.Value.Date < userTime.Date)
        {
            cust.LastAccessTime = userTime;
        }

        await dbContext.SaveChangesAsync(context.RequestAborted);

        await cache.SetAsync($"Customer_{uniqueName}", cust, context.RequestAborted);
    }

    private static bool ShouldUpdateLastAccessTime(Customer customer, ILogger<EnsureCustomerExist> logger, out DateTimeOffset userTime)
    {
        userTime = GetUserDateTimeOffSetNow(customer, logger);

        if (customer.LastAccessTime == null)
        {
            return true;
        }

        if (customer.LastAccessTime.Value < userTime &&
            userTime - customer.LastAccessTime.Value > TimeSpan.FromMinutes(5))
        {
            return true;
        }

        return false;
    }
}
