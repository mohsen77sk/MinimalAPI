using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Minimal.Api.Features.People.Commands;
using Minimal.Api.Features.People.Models;
using Minimal.Api.Models;
using Minimal.DataAccess;
using Minimal.Domain;
using Minimal.IntegrationTest.Helpers;

namespace Minimal.IntegrationTest.Features;

[Collection("Integration tests")]
public class PeopleModuleTests : BaseModuleTests
{
    public PeopleModuleTests(TestWebApplicationFactory<Program> factory) : base(factory)
    {
    }

    public static IEnumerable<object[]> InvalidPeopleForCreate => new[]
    {
        new object[] { new CreatePerson { FirstName = "", LastName = "Valid", Gender = GenderEnum.Male }, "FirstName", "'First Name' must not be empty." },
        new object[] { new CreatePerson { FirstName = "Valid", LastName = "", Gender = GenderEnum.Male }, "LastName", "'Last Name' must not be empty." },
        new object[] { new CreatePerson { FirstName = "a", LastName = "Valid", Gender = GenderEnum.Male }, "FirstName", "'First Name' must be between 2 and 25 characters. You entered 1 characters." },
        new object[] { new CreatePerson { FirstName = "Valid", LastName = "b", Gender = GenderEnum.Male }, "LastName", "'Last Name' must be between 2 and 25 characters. You entered 1 characters." },
        new object[] { new CreatePerson { FirstName = "Valid", LastName = "Name" }, "Gender", "'Gender' has a range of values which does not include '0'." },
        new object[] { new CreatePerson { FirstName = "Valid", LastName = "Name", Gender = GenderEnum.Male, NationalCode = "1" }, "NationalCode", "'National Code' must be 10 characters in length. You entered 1 characters." },
    };

    public static IEnumerable<object[]> InvalidPeopleForUpdate => new[]
    {
        new object[] { new UpdatePerson { FirstName = "Valid", LastName = "Name", Gender = GenderEnum.Male }, "Id", "'Id' must not be empty." },
        new object[] { new UpdatePerson { Id = 1, FirstName = "", LastName = "Valid", Gender = GenderEnum.Male }, "FirstName", "'First Name' must not be empty." },
        new object[] { new UpdatePerson { Id = 1, FirstName = "Valid", LastName = "", Gender = GenderEnum.Male }, "LastName", "'Last Name' must not be empty." },
        new object[] { new UpdatePerson { Id = 1, FirstName = "a", LastName = "Valid", Gender = GenderEnum.Male }, "FirstName", "'First Name' must be between 2 and 25 characters. You entered 1 characters." },
        new object[] { new UpdatePerson { Id = 1, FirstName = "Valid", LastName = "b", Gender = GenderEnum.Male }, "LastName", "'Last Name' must be between 2 and 25 characters. You entered 1 characters." },
        new object[] { new UpdatePerson { Id = 1, FirstName = "Valid", LastName = "Name" }, "Gender", "'Gender' has a range of values which does not include '0'." },
        new object[] { new UpdatePerson { Id = 1, FirstName = "Valid", LastName = "Name", Gender = GenderEnum.Male, NationalCode = "1" }, "NationalCode", "'National Code' must be 10 characters in length. You entered 1 characters." },
    };

    [Theory]
    [MemberData(nameof(InvalidPeopleForCreate))]
    public async Task CreatePersonWithValidationProblems(CreatePerson person, string propertyName, string errorMessage)
    {
        var response = await _httpClient.PostAsJsonAsync("/api/person", person);

        await AssertValidationErrorAsync(response, propertyName, errorMessage);
    }

    [Theory]
    [MemberData(nameof(InvalidPeopleForUpdate))]
    public async Task UpdatePersonWithValidationProblems(UpdatePerson person, string propertyName, string errorMessage)
    {
        var response = await _httpClient.PutAsJsonAsync("/api/person", person);

        await AssertValidationErrorAsync(response, propertyName, errorMessage);
    }

    [Fact]
    public async Task CreatePerson()
    {
        var nationalCode = NewNationalCode();
        var newPerson = new CreatePerson
        {
            FirstName = "First name",
            LastName = "Last name",
            NationalCode = nationalCode,
            Gender = GenderEnum.Male,
            Birthday = new DateTimeOffset(1993, 12, 23, 0, 0, 0, TimeSpan.Zero),
            Note = "Create person integration test"
        };

        try
        {
            var response = await _httpClient.PostAsJsonAsync("/api/person", newPerson);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = await response.Content.ReadFromJsonAsync<PersonGetDto>();

            Assert.NotNull(result);
            Assert.True(result.Id > 0);
            Assert.False(string.IsNullOrWhiteSpace(result.Code));
            Assert.Equal(newPerson.FirstName, result.FirstName);
            Assert.Equal(newPerson.LastName, result.LastName);
            Assert.Equal(newPerson.Gender, result.Gender);
            Assert.Equal(newPerson.NationalCode, result.NationalCode);
            Assert.Equal(newPerson.Birthday, result.Birthday);
            Assert.Equal(newPerson.Note, result.Note);
            Assert.True(result.IsActive);

            using var scope = _factory.Services.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.True(await context.People.AnyAsync(x => x.Id == result.Id && x.NationalCode == nationalCode));
        }
        finally
        {
            await CleanupPersonAsync(null, nationalCode);
        }
    }

    [Fact]
    public async Task UpdatePerson()
    {
        var person = await CreateNewPerson();
        var updatePerson = new UpdatePerson
        {
            Id = person.Id,
            FirstName = "Updated name",
            LastName = "Updated surname",
            NationalCode = "",
            Gender = GenderEnum.Female,
            Birthday = new DateTimeOffset(1993, 12, 23, 0, 0, 0, TimeSpan.Zero),
            Note = "Updated person integration test"
        };

        try
        {
            var response = await _httpClient.PutAsJsonAsync("/api/person", updatePerson);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = await response.Content.ReadFromJsonAsync<PersonGetDto>();

            Assert.NotNull(result);
            Assert.Equal(updatePerson.Id, result.Id);
            Assert.Equal(updatePerson.FirstName, result.FirstName);
            Assert.Equal(updatePerson.LastName, result.LastName);
            Assert.Equal(updatePerson.Gender, result.Gender);
            Assert.Equal(updatePerson.NationalCode, result.NationalCode);
            Assert.Equal(updatePerson.Birthday, result.Birthday);
            Assert.Equal(updatePerson.Note, result.Note);
            Assert.True(result.IsActive);

            using var scope = _factory.Services.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var savedPerson = await context.People.AsNoTracking().SingleAsync(x => x.Id == person.Id);
            Assert.Equal(updatePerson.FirstName, savedPerson.FirstName);
            Assert.Equal(updatePerson.NationalCode, savedPerson.NationalCode);
        }
        finally
        {
            await CleanupPersonAsync(person.Id, null);
        }
    }

    [Fact]
    public async Task UpdateStatusPersonPersistsBothStatusTransitions()
    {
        var person = await CreateNewPerson();

        try
        {
            foreach (var isActive in new[] { false, true })
            {
                var response = await _httpClient.PatchAsJsonAsync("/api/person", new UpdateStatusPerson
                {
                    Id = person.Id,
                    IsActive = isActive
                });

                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                var result = await response.Content.ReadFromJsonAsync<PersonGetDto>();
                Assert.NotNull(result);
                Assert.Equal(person.Id, result.Id);
                Assert.Equal(isActive, result.IsActive);
            }

            using var scope = _factory.Services.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var savedPerson = await context.People.AsNoTracking().SingleAsync(x => x.Id == person.Id);
            Assert.True(savedPerson.IsActive);
        }
        finally
        {
            await CleanupPersonAsync(person.Id, null);
        }
    }

    [Fact]
    public async Task GetPersonReturnsTheRequestedPerson()
    {
        var person = await CreateNewPerson();

        try
        {
            var response = await _httpClient.GetAsync($"/api/person/{person.Id}");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = await response.Content.ReadFromJsonAsync<PersonGetDto>();

            Assert.NotNull(result);
            Assert.Equal(person.Id, result.Id);
            Assert.Equal(person.Code, result.Code);
            Assert.Equal(person.FirstName, result.FirstName);
            Assert.Equal(person.LastName, result.LastName);
            Assert.Equal(person.Gender, result.Gender);
            Assert.Equal(person.NationalCode, result.NationalCode);
            Assert.Equal(person.Birthday, result.Birthday);
            Assert.Equal(person.Note, result.Note);
            Assert.Equal(person.IsActive, result.IsActive);
        }
        finally
        {
            await CleanupPersonAsync(person.Id, null);
        }
    }

    [Fact]
    public async Task GetAllPeopleFiltersBySearchAndStatus()
    {
        var nationalCode = NewNationalCode();
        var personRequest = new CreatePerson
        {
            FirstName = $"Search{Guid.NewGuid():N}"[..14],
            LastName = "Filter test",
            NationalCode = nationalCode,
            Gender = GenderEnum.Other
        };
        int? personId = null;

        try
        {
            var createResponse = await _httpClient.PostAsJsonAsync("/api/person", personRequest);
            Assert.Equal(HttpStatusCode.OK, createResponse.StatusCode);
            var createdPerson = await createResponse.Content.ReadFromJsonAsync<PersonGetDto>();
            Assert.NotNull(createdPerson);
            personId = createdPerson.Id;

            var statusResponse = await _httpClient.PatchAsJsonAsync("/api/person", new UpdateStatusPerson
            {
                Id = createdPerson.Id,
                IsActive = false
            });
            Assert.Equal(HttpStatusCode.OK, statusResponse.StatusCode);

            var response = await _httpClient.GetAsync(
                $"/api/person/all?Search={Uri.EscapeDataString(personRequest.FirstName)}&IsActive=false&Page=1&PageSize=1");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = await response.Content.ReadFromJsonAsync<PageList<PersonGetDto>>();
            Assert.NotNull(result);
            Assert.Equal(1, result.Total);
            Assert.Equal(1, result.Page);
            Assert.Equal(1, result.PageSize);
            Assert.Collection(result.Items, item => Assert.Equal(createdPerson.Id, item.Id));
        }
        finally
        {
            await CleanupPersonAsync(personId, nationalCode);
        }
    }

    [Fact]
    public async Task PersonLookupContainsOnlyActivePeople()
    {
        var nationalCode = NewNationalCode();
        var request = new CreatePerson
        {
            FirstName = "Lookup test",
            LastName = "Person",
            NationalCode = nationalCode,
            Gender = GenderEnum.Other
        };

        try
        {
            var createResponse = await _httpClient.PostAsJsonAsync("/api/person", request);
            Assert.Equal(HttpStatusCode.OK, createResponse.StatusCode);
            var person = await createResponse.Content.ReadFromJsonAsync<PersonGetDto>();
            Assert.NotNull(person);

            var activeLookupResponse = await _httpClient.GetAsync("/api/person/lookup");
            Assert.Equal(HttpStatusCode.OK, activeLookupResponse.StatusCode);
            var activePeople = await activeLookupResponse.Content.ReadFromJsonAsync<List<LookupDto>>();
            Assert.NotNull(activePeople);
            Assert.Contains(activePeople, item => item.Id == person.Id);

            var statusResponse = await _httpClient.PatchAsJsonAsync("/api/person", new UpdateStatusPerson
            {
                Id = person.Id,
                IsActive = false
            });
            Assert.Equal(HttpStatusCode.OK, statusResponse.StatusCode);

            var inactiveLookupResponse = await _httpClient.GetAsync("/api/person/lookup");
            Assert.Equal(HttpStatusCode.OK, inactiveLookupResponse.StatusCode);
            var inactiveLookup = await inactiveLookupResponse.Content.ReadFromJsonAsync<List<LookupDto>>();
            Assert.NotNull(inactiveLookup);
            Assert.DoesNotContain(inactiveLookup, item => item.Id == person.Id);
        }
        finally
        {
            await CleanupPersonAsync(null, nationalCode);
        }
    }

    [Fact]
    public async Task GetAndUpdateMissingPersonReturnNotFound()
    {
        var getResponse = await _httpClient.GetAsync("/api/person/2147483647");
        Assert.Equal(HttpStatusCode.NotFound, getResponse.StatusCode);

        var updateResponse = await _httpClient.PutAsJsonAsync("/api/person", new UpdatePerson
        {
            Id = int.MaxValue,
            FirstName = "Missing",
            LastName = "Person",
            Gender = GenderEnum.Male
        });
        Assert.Equal(HttpStatusCode.NotFound, updateResponse.StatusCode);
    }

    private static string NewNationalCode() =>
        Random.Shared.Next(1_000_000_000, 2_000_000_000).ToString();

    private async Task AssertValidationErrorAsync(HttpResponseMessage response, string propertyName, string errorMessage)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<ValidationError>();
        Assert.NotNull(result);
        Assert.NotNull(result.Errors);
        Assert.True(result.Errors.TryGetValue(propertyName, out var errors), $"Expected an error for {propertyName}.");
        Assert.NotNull(errors);
        Assert.Contains(errorMessage, errors);
    }

    private async Task CleanupPersonAsync(int? personId, string? nationalCode)
    {
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var person = personId.HasValue
            ? await context.People.SingleOrDefaultAsync(x => x.Id == personId.Value)
            : await context.People.SingleOrDefaultAsync(x => x.NationalCode == nationalCode);

        if (person is null)
        {
            return;
        }

        if (await context.Accounts.AnyAsync(account => account.People.Any(accountPerson => accountPerson.Id == person.Id)))
        {
            throw new InvalidOperationException($"Cannot clean up person {person.Id} while an account still references them.");
        }

        context.People.Remove(person);
        await context.SaveChangesAsync();
    }
}
