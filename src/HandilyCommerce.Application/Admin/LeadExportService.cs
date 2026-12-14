using System.Globalization;
using HandilyCommerce.Application.Leads;
using HandilyCommerce.Domain.Admin;
using HandilyCommerce.Domain.Leads;

namespace HandilyCommerce.Application.Admin;

/// <summary>Use case: export leads as CSV (admin), newest first, optional status filter.</summary>
public sealed class LeadExportService(ILeadRepository repository, TimeProvider clock) : ILeadExportPort
{
    /// <summary>File name date follows the admin's day in Brazil (UTC-3, no DST).</summary>
    private static readonly TimeZoneInfo BrazilTime = TimeZoneInfo.CreateCustomTimeZone("BRT", TimeSpan.FromHours(-3), "BRT", "BRT");

    public AdminResult<LeadExport> Export(string? status)
    {
        LeadStatus? statusFilter = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!AdminValidation.TryParseEnum<LeadStatus>(status, out var parsed))
            {
                return AdminResult<LeadExport>.Invalid(new Dictionary<string, string[]>
                {
                    ["status"] = ["Status inválido. Use Novo, Contatado ou Descartado."],
                });
            }

            statusFilter = parsed;
        }

        var (items, _) = repository.List(statusFilter, 0, int.MaxValue);
        var ordered = items.OrderByDescending(l => l.CreatedAt).ThenBy(l => l.Id);
        var date = TimeZoneInfo.ConvertTime(clock.GetUtcNow(), BrazilTime).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        return AdminResult<LeadExport>.Success(new LeadExport(LeadCsvFormatter.Format(ordered), $"leads-{date}.csv"));
    }
}
