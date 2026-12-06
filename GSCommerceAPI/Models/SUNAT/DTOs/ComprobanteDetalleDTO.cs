namespace GSCommerceAPI.Models.SUNAT.DTOs
{
    public class ComprobanteDetalleDTO
    {
        public int Item { get; set; }
        public string CodigoItem { get; set; } = string.Empty;
        public string DescripcionItem { get; set; } = string.Empty;

        public string UnidadMedida { get; set; } = "NIU";
        public decimal Cantidad { get; set; }

        public decimal PrecioUnitarioSinIGV { get; set; }
        public decimal PrecioUnitarioConIGV { get; set; }

        // Valor de venta de la línea (base imponible). Si no se asigna, se deriva del PU sin IGV.
        private decimal? _totalSinIgv;
        public decimal TotalSinIGV
        {
            get => _totalSinIgv ?? Math.Round(Cantidad * PrecioUnitarioSinIGV, 2, MidpointRounding.AwayFromZero);
            set => _totalSinIgv = value;
        }

        public decimal IGV { get; set; }
        public decimal Total => Math.Round(TotalSinIGV + IGV, 2, MidpointRounding.AwayFromZero);
    }
}
