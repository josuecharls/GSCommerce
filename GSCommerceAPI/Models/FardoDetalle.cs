namespace GSCommerceAPI.Models;

public partial class FardoDetalle
{
    public int IdFardoDetalle { get; set; }

    public int IdFardo { get; set; }

    public string IdArticulo { get; set; } = null!;

    public string Descripcion { get; set; } = null!;

    public int Cantidad { get; set; }

    public virtual Fardo IdFardoNavigation { get; set; } = null!;

    public virtual Articulo IdArticuloNavigation { get; set; } = null!;
}
