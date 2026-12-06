using System;
using System.Collections.Generic;

namespace GSCommerceAPI.Models;

public partial class Fardo
{
    public int IdFardo { get; set; }

    public string Nombre { get; set; } = null!;

    public int IdAlmacen { get; set; }

    public DateOnly Fecha { get; set; }

    public DateTime FechaRegistro { get; set; }

    public DateTime? FechaConfirmacion { get; set; }

    /// <summary>R = Registro (editable), C = Confirmado (bloqueado).</summary>
    public string Estado { get; set; } = "R";

    public int IdUsuario { get; set; }

    public int? IdUsuarioConfirmacion { get; set; }

    public int? IdGuiaRemision { get; set; }

    public int TotalUnidades { get; set; }

    public virtual Almacen IdAlmacenNavigation { get; set; } = null!;

    public virtual ICollection<FardoDetalle> FardoDetalles { get; set; } = new List<FardoDetalle>();
}
