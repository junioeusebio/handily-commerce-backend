using HandilyCommerce.Domain.Admin;

namespace HandilyCommerce.Domain.Leads;

/// <summary>CSV export produced by the admin lead export use case.</summary>
/// <param name="Csv">CSV text (UTF-8, without BOM).</param>
/// <param name="FileName">Download file name (<c>leads-YYYYMMDD.csv</c>).</param>
public sealed record LeadExport(string Csv, string FileName);

/// <summary>Driving port: admin lead CSV export (implemented in Application).</summary>
public interface ILeadExportPort
{
    /// <summary>Exports leads (newest first), optionally filtered by status text.</summary>
    AdminResult<LeadExport> Export(string? status);
}
