using HandilyCommerce.Application.Leads;
using HandilyCommerce.Domain.Leads;

namespace HandilyCommerce.Application.Tests.Leads;

public class LeadCsvFormatterTests
{
    private static readonly Guid Id = Guid.Parse("11111111-1111-1111-1111-111111111111");

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("Ana", "Ana")]
    [InlineData("São Paulo", "São Paulo")]
    [InlineData("a;b", "\"a;b\"")]
    [InlineData("diz \"oi\"", "\"diz \"\"oi\"\"\"")]
    [InlineData("linha1\nlinha2", "\"linha1\nlinha2\"")]
    [InlineData("linha1\r\nlinha2", "\"linha1\r\nlinha2\"")]
    public void Escape_QuotesOnlyWhenNeeded(string? input, string expected) =>
        Assert.Equal(expected, LeadCsvFormatter.Escape(input));

    [Theory]
    [InlineData("=1+1", "'=1+1")]
    [InlineData("+55", "'+55")]
    [InlineData("-2", "'-2")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    [InlineData("\tcmd", "'\tcmd")]
    [InlineData("\rcmd", "\"'\rcmd\"")]
    [InlineData("=HYPERLINK(\"x\";\"y\")", "\"'=HYPERLINK(\"\"x\"\";\"\"y\"\")\"")]
    public void Escape_NeutralisesFormulas(string input, string expected) =>
        Assert.Equal(expected, LeadCsvFormatter.Escape(input));

    [Fact]
    public void Format_WritesPortugueseHeaderAndAllFields()
    {
        var lead = new Lead(Id, "Ana", "ana@x.com", "Recife", "Olá", new DateTimeOffset(2026, 12, 14, 20, 5, 9, TimeSpan.Zero),
            LeadStatus.Contatado, "Ligar", "11912345678");

        var csv = LeadCsvFormatter.Format([lead]);

        var lines = csv.Split("\r\n");
        Assert.Equal("Id;Data de criação;Nome;E-mail;Telefone;Município;Mensagem;Status;Nota interna", lines[0]);
        Assert.Equal($"{Id};2026-12-14 20:05:09;Ana;ana@x.com;11912345678;Recife;Olá;Contatado;Ligar", lines[1]);
        Assert.Equal(string.Empty, lines[2]);
    }

    [Fact]
    public void Format_EmptyList_WritesOnlyHeader()
    {
        var csv = LeadCsvFormatter.Format([]);

        Assert.Equal("Id;Data de criação;Nome;E-mail;Telefone;Município;Mensagem;Status;Nota interna\r\n", csv);
    }

    [Fact]
    public void Format_OptionalFieldsNull_WritesEmptyCells()
    {
        var lead = new Lead(Id, "Bia", "bia@x.com", "Olinda", null, DateTimeOffset.UnixEpoch);

        var row = LeadCsvFormatter.Format([lead]).Split("\r\n")[1];

        Assert.Equal($"{Id};1970-01-01 00:00:00;Bia;bia@x.com;;Olinda;;Novo;", row);
    }

    [Fact]
    public void Format_Throws_WhenLeadsNull() =>
        Assert.Throws<ArgumentNullException>(() => LeadCsvFormatter.Format(null!));
}
