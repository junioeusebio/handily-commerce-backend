using HandilyCommerce.Application.Admin;
using HandilyCommerce.Application.Tests.Fakes;
using HandilyCommerce.Domain.Leads;

namespace HandilyCommerce.Application.Tests.Admin;

public class LeadExportServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    private static (LeadExportService Sut, InMemoryLeadRepository Repo) Create(params Lead[] leads)
    {
        var repo = new InMemoryLeadRepository();
        repo.Leads.AddRange(leads);
        return (new LeadExportService(repo, new FixedClock(Now)), repo);
    }

    private static Lead NewLead(string name, int minutesAgo, LeadStatus status = LeadStatus.Novo) =>
        new(Guid.NewGuid(), name, "ana@x.com", "Recife", null, Now.AddMinutes(-minutesAgo), status);

    private static string[] Names(string csv) =>
        csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(l => l.Split(';')[2]).ToArray();

    [Fact]
    public void Export_AllLeads_NewestFirst_WithDatedFileName()
    {
        var (sut, _) = Create(NewLead("Antiga", 10), NewLead("Nova", 1), NewLead("Media", 5));

        var result = sut.Export(null);

        Assert.True(result.IsSuccess);
        Assert.Equal(["Nova", "Media", "Antiga"], Names(result.Value!.Csv));
        Assert.Equal("leads-20261214.csv", result.Value.FileName);
    }

    [Fact]
    public void Export_FileNameUsesBrazilDate()
    {
        var repo = new InMemoryLeadRepository();
        // 2026-12-15 01:30 UTC = 2026-12-14 22:30 in Brazil.
        var sut = new LeadExportService(repo, new FixedClock(new DateTimeOffset(2026, 12, 15, 1, 30, 0, TimeSpan.Zero)));

        var result = sut.Export(null);

        Assert.Equal("leads-20261214.csv", result.Value!.FileName);
    }

    [Fact]
    public void Export_FiltersByStatus()
    {
        var (sut, _) = Create(NewLead("Nova", 1), NewLead("Feita", 2, LeadStatus.Contatado));

        var result = sut.Export("contatado");

        Assert.Equal(["Feita"], Names(result.Value!.Csv));
    }

    [Fact]
    public void Export_NoLeads_ReturnsOnlyHeader()
    {
        var (sut, _) = Create();

        var result = sut.Export(" ");

        Assert.True(result.IsSuccess);
        Assert.Empty(Names(result.Value!.Csv));
    }

    [Fact]
    public void Export_InvalidStatus_ReturnsValidationError()
    {
        var (sut, _) = Create();

        var result = sut.Export("Outro");

        Assert.False(result.IsSuccess);
        Assert.True(result.Errors.ContainsKey("status"));
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
