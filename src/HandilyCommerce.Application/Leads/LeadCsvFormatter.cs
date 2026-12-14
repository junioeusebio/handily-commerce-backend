using System.Globalization;
using System.Text;
using HandilyCommerce.Domain.Leads;

namespace HandilyCommerce.Application.Leads;

/// <summary>
/// Formats leads as CSV for spreadsheets in pt-BR: separator <c>;</c>, CRLF line endings,
/// RFC 4180 quoting and formula-injection neutralisation (leading <c>'</c>).
/// </summary>
public static class LeadCsvFormatter
{
    public const char Separator = ';';

    private const string LineEnd = "\r\n";
    private static readonly string[] Header =
        ["Id", "Data de criação", "Nome", "E-mail", "Telefone", "Município", "Mensagem", "Status", "Nota interna"];

    /// <summary>Returns the CSV text (without BOM; the HTTP layer adds it).</summary>
    public static string Format(IEnumerable<Lead> leads)
    {
        ArgumentNullException.ThrowIfNull(leads);

        var csv = new StringBuilder();
        AppendRow(csv, Header);
        foreach (var lead in leads)
        {
            AppendRow(csv,
            [
                lead.Id.ToString(),
                lead.CreatedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                lead.Name,
                lead.Email,
                lead.Phone,
                lead.Municipality,
                lead.Message,
                lead.Status.ToString(),
                lead.InternalNote,
            ]);
        }

        return csv.ToString();
    }

    /// <summary>Escapes one field: neutralises formulas, then quotes when needed.</summary>
    public static string Escape(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var safe = IsFormulaStart(value[0]) ? "'" + value : value;
        var mustQuote = safe.Contains(Separator) || safe.Contains('"') || safe.Contains('\n') || safe.Contains('\r');
        return mustQuote ? "\"" + safe.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : safe;
    }

    private static bool IsFormulaStart(char c) => c is '=' or '+' or '-' or '@' or '\t' or '\r';

    private static void AppendRow(StringBuilder csv, IReadOnlyList<string?> fields)
    {
        for (var i = 0; i < fields.Count; i++)
        {
            if (i > 0)
            {
                csv.Append(Separator);
            }

            csv.Append(Escape(fields[i]));
        }

        csv.Append(LineEnd);
    }
}
