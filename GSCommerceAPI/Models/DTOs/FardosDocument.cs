using GSCommerce.Client.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace GSCommerceAPI.Models.DTOs;

public class FardosDocument : IDocument
{
    private readonly string _titulo;
    private readonly List<FardoDTO> _fardos;

    public FardosDocument(string titulo, List<FardoDTO> fardos)
    {
        _titulo = titulo;
        _fardos = fardos;
    }

    public DocumentMetadata GetMetadata() => DocumentMetadata.Default;

    public void Compose(IDocumentContainer container)
    {
        // 2 fardos por página
        for (int i = 0; i < _fardos.Count; i += 2)
        {
            var lote = _fardos.Skip(i).Take(2).ToList();
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(20);
                page.DefaultTextStyle(x => x.FontSize(9));

                page.Header().Column(header =>
                {
                    header.Item().Text(_titulo).Bold().FontSize(14).AlignCenter();
                    header.Item().PaddingVertical(4).LineHorizontal(1);
                });

                page.Content().Column(col =>
                {
                    col.Spacing(16);
                    foreach (var fardo in lote)
                        col.Item().Element(e => ComposeFardo(e, fardo));
                });

                page.Footer().AlignCenter().Text(txt =>
                {
                    txt.Span("Página ");
                    txt.CurrentPageNumber();
                    txt.Span(" / ");
                    txt.TotalPages();
                });
            });
        }

        if (_fardos.Count == 0)
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(20);
                page.Header().Text(_titulo).Bold().FontSize(14).AlignCenter();
                page.Content().PaddingTop(40).Text("Sin fardos para el filtro seleccionado.").AlignCenter();
            });
        }
    }

    private static void ComposeFardo(IContainer container, FardoDTO fardo)
    {
        container.Border(1).Padding(8).Column(col =>
        {
            col.Item().Row(row =>
            {
                row.RelativeItem().Text($"Fardo: {fardo.Nombre}").Bold().FontSize(11);
                row.ConstantItem(120).AlignRight().Text($"Total: {fardo.TotalUnidades} und.").Bold();
            });
            col.Item().Text($"Estado: {(fardo.Estado == "C" ? "Confirmado" : "En registro")}  |  Registro: {fardo.FechaRegistro:dd/MM/yyyy HH:mm}")
                .FontSize(8).FontColor(Colors.Grey.Darken1);
            col.Item().PaddingTop(4).Table(table =>
            {
                table.ColumnsDefinition(cols =>
                {
                    cols.ConstantColumn(60);
                    cols.RelativeColumn();
                    cols.ConstantColumn(50);
                });

                table.Header(h =>
                {
                    h.Cell().Background(Colors.Grey.Lighten3).Padding(2).Text("Código").Bold();
                    h.Cell().Background(Colors.Grey.Lighten3).Padding(2).Text("Descripción").Bold();
                    h.Cell().Background(Colors.Grey.Lighten3).Padding(2).AlignRight().Text("Cant.").Bold();
                });

                foreach (var d in fardo.Detalles.OrderBy(x => x.IdArticulo))
                {
                    table.Cell().Padding(2).Text(d.IdArticulo);
                    table.Cell().Padding(2).Text(d.Descripcion);
                    table.Cell().Padding(2).AlignRight().Text(d.Cantidad.ToString());
                }
            });
        });
    }
}
