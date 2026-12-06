namespace GSCommerce.Client.Models
{
    public class AlmacenDTO
    {
        public int IdAlmacen { get; set; }
        public string Nombre { get; set; } = string.Empty;
        public bool EsTienda { get; set; } = true;
        public string Direccion { get; set; } = string.Empty;
        public string? Dpd { get; set; }
        public string? Telefono { get; set; }
        public string? Celular { get; set; }
        public string? RazonSocial { get; set; }
        public string? Ruc { get; set; }
        public bool Estado { get; set; } = true;
        public string? Ubigeo { get; set; }
        public string Moneda { get; set; } = "PEN";

        // SUNAT / emisor
        public string? Certificado { get; set; }
        public string? PasswordCertificado { get; set; }
        public string? Abreviacion { get; set; }
        public string? UsuarioSol { get; set; }
        public string? ClaveSol { get; set; }
        public bool AfectoIgv { get; set; } = true;

        // API GRE (solo en create/edit; no se listan en GET listado)
        public string? GreClientId { get; set; }
        public string? GreClientSecret { get; set; }

        /// <summary>Indica si el RUC ya tiene certificado en disco/BD (para UI).</summary>
        public bool TieneCertificadoConfigurado { get; set; }

        /// <summary>Indica si el RUC ya tiene ClientId/Secret GRE.</summary>
        public bool TieneGreConfigurado { get; set; }
    }

    public class AlmacenEmisorDTO
    {
        public string Ruc { get; set; } = string.Empty;
        public string? RazonSocial { get; set; }
        public string? Abreviacion { get; set; }
        public string? UsuarioSol { get; set; }
        public string? ClaveSol { get; set; }
        public bool AfectoIgv { get; set; }
        public string? Certificado { get; set; }
        public bool TieneCertificadoConfigurado { get; set; }
        public bool TieneGreConfigurado { get; set; }
        public int IdAlmacenReferencia { get; set; }
    }
}
