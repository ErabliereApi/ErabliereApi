using ErabliereApi.Depot.Sql;
using ErabliereApi.Donnees;
using ErabliereApi.Integration.Test.ApplicationFactory;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading.Tasks;
using Xunit;

namespace ErabliereApi.Integration.Test;

public class RappelProchainePeriodeTest(SupabaseApplicationFactory<Startup> factory) : IClassFixture<SupabaseApplicationFactory<Startup>>
{
    private const byte Lecture = 1;
    private const byte Modification = 4;

    [Theory]
    [InlineData(null, HttpStatusCode.Forbidden)]
    [InlineData(Lecture, HttpStatusCode.Forbidden)]
    [InlineData(Modification, HttpStatusCode.OK)]
    public async Task ExigeLeDroitDeModificationSurLErabliere(byte? acces, HttpStatusCode attendu)
    {
        var courriel = $"utilisateur-{Guid.NewGuid():N}@exemple.com";
        var idCustomer = Guid.NewGuid();
        var idErabliere = Guid.NewGuid();
        var idNote = Guid.NewGuid();

        using (var scope = factory.Services.CreateScope())
        {
            var depot = scope.ServiceProvider.GetRequiredService<ErabliereDbContext>();

            depot.Customers.Add(new Customer
            {
                Id = idCustomer,
                Name = "Appelant",
                Email = courriel,
                UniqueName = courriel,
                AccountType = "Supabase",
                AcceptTermsAt = DateTimeOffset.Now
            });
            depot.Erabliere.Add(new Erabliere { Id = idErabliere, Nom = $"Érablière {idErabliere}" });
            // Tous les droits sur une autre érablière, qui ne doivent rien donner sur celle-ci
            var autreErabliere = new Erabliere { Id = Guid.NewGuid(), Nom = $"Autre {idErabliere}" };
            depot.Erabliere.Add(autreErabliere);
            depot.CustomerErablieres.Add(new CustomerErabliere { IdCustomer = idCustomer, IdErabliere = autreErabliere.Id, Access = 15 });
            if (acces != null)
            {
                depot.CustomerErablieres.Add(new CustomerErabliere { IdCustomer = idCustomer, IdErabliere = idErabliere, Access = acces.Value });
            }
            // Sans périodicité, l'action désactive le rappel
            depot.Notes.Add(new Note { Id = idNote, IdErabliere = idErabliere, Title = "Note" });
            depot.Rappels.Add(new Rappel { Id = Guid.NewGuid(), IdErabliere = idErabliere, NoteId = idNote, IsActive = true });

            await depot.SaveChangesAsync();
        }

        using var request = new HttpRequestMessage(HttpMethod.Put, $"/Erablieres/{idErabliere}/Notes/{idNote}/RappelProchainePeriode");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", factory.CreerJeton(courriel));
        using var response = await factory.CreateClient().SendAsync(request);

        Assert.Equal(attendu, response.StatusCode);

        using var lecture = new HttpRequestMessage(HttpMethod.Get, $"/Erablieres/{idErabliere}/Notes");
        lecture.Headers.Authorization = request.Headers.Authorization;
        using var reponseLecture = await factory.CreateClient().SendAsync(lecture);

        Assert.Equal(acces == Lecture ? HttpStatusCode.OK : HttpStatusCode.Forbidden, reponseLecture.StatusCode);

        using var verification = factory.Services.CreateScope();
        var rappel = await verification.ServiceProvider.GetRequiredService<ErabliereDbContext>().Rappels.AsNoTracking().SingleAsync(r => r.NoteId == idNote);
        Assert.Equal(attendu != HttpStatusCode.OK, rappel.IsActive);
    }
}
