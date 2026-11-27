namespace GSCommerce.Client.Models.SUNAT
{
    public class PendienteSunatDTO
    {
        public int IdFe { get; set; }
        public string Tienda { get; set; } = string.Empty;
        public int? IdAlmacen { get; set; }
        public string TipoDoc { get; set; } = string.Empty;
        public string? Numero { get; set; }
        public string? Fecha { get; set; }
        public decimal? Apagar { get; set; }
        public string Hash { get; set; } = string.Empty;
        public bool EnviadoSunat { get; set; }
        public DateTime? FechaEnvio { get; set; }
        public DateTime? FechaRespuestaSunat { get; set; }
        public string? RespuestaSunat { get; set; }
        public string? TicketSunat { get; set; }
        public string? Xml { get; set; }
        public int IdComprobante { get; set; }
        /// <summary>True si IdComprobante corresponde a IdNc (nota de crédito).</summary>
        public bool EsNota { get; set; }
        public string EstadoSunat { get; set; } = string.Empty;

    }
}
