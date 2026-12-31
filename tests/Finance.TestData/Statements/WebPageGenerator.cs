using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace ProductivityApp.Finance.Testing;

/// <summary>A page of a bank's website printed as a PDF (invented): a line of text above a table of operations, without any period.</summary>
public static class WebPageGenerator
{
    /// <param name="lines">The heading of the table, then its lines: a day, a label and two amounts.</param>
    public static byte[] Pdf(string above, params string[][] lines)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        return Document.Create(d => d.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(40);
            page.Content().Column(col =>
            {
                col.Item().PaddingBottom(20).Text(above);
                col.Item().Table(t =>
                {
                    t.ColumnsDefinition(c => { c.ConstantColumn(90); c.RelativeColumn(); c.ConstantColumn(80); c.ConstantColumn(80); });
                    foreach (var cell in lines.SelectMany(l => l)) t.Cell().PaddingVertical(4).Text(cell);
                });
            });
        })).GeneratePdf();
    }
}
