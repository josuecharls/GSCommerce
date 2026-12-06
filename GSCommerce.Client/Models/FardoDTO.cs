namespace GSCommerce.Client.Models;

public class FardoDTO
{
    public int IdFardo { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public int IdAlmacen { get; set; }
    public string? NombreAlmacen { get; set; }
    public DateTime Fecha { get; set; }
    public DateTime FechaRegistro { get; set; }
    public DateTime? FechaConfirmacion { get; set; }
    /// <summary>R = Registro, C = Confirmado</summary>
    public string Estado { get; set; } = "R";
    public int IdUsuario { get; set; }
    public int? IdUsuarioConfirmacion { get; set; }
    public int? IdGuiaRemision { get; set; }
    public int TotalUnidades { get; set; }
    public List<FardoDetalleDTO> Detalles { get; set; } = new();
}

public class FardoDetalleDTO
{
    public int IdFardoDetalle { get; set; }
    public int IdFardo { get; set; }
    public string IdArticulo { get; set; } = string.Empty;
    public string Descripcion { get; set; } = string.Empty;
    public int Cantidad { get; set; }
}

public class FardoGuardarRequest
{
    public int IdAlmacen { get; set; }
    public DateTime Fecha { get; set; }
    public List<FardoDetalleDTO> Detalles { get; set; } = new();
}

public class FardoActualizarRequest
{
    public List<FardoDetalleDTO> Detalles { get; set; } = new();
}

public class FardoConfirmarRequest
{
    public int IdAlmacen { get; set; }
    public DateTime Fecha { get; set; }
}

public class FardoConsolidadoItemDTO
{
    public string IdArticulo { get; set; } = string.Empty;
    public string Descripcion { get; set; } = string.Empty;
    public int Cantidad { get; set; }
}

public class FardoConsolidadoDTO
{
    public int IdAlmacen { get; set; }
    public string NombreAlmacen { get; set; } = string.Empty;
    public DateTime Fecha { get; set; }
    public string? RucRemitente { get; set; }
    public string? RazonSocialRemitente { get; set; }
    public string? DireccionRemitente { get; set; }
    public string? UbigeoRemitente { get; set; }
    public string? SerieGuia { get; set; }
    public List<FardoConsolidadoItemDTO> Items { get; set; } = new();
}
