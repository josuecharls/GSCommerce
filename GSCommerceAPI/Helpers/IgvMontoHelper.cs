using GSCommerceAPI.Models.SUNAT.DTOs;

namespace GSCommerceAPI.Helpers
{
    /// <summary>
    /// Cálculo de IGV/base por línea partiendo del total con IGV,
    /// para que base + IGV = total exacto (evita 79.99 / 90.02 en SUNAT).
    /// </summary>
    public static class IgvMontoHelper
    {
        public const decimal FactorIgv = 1.18m;

        public static decimal Round2(decimal value) =>
            Math.Round(value, 2, MidpointRounding.AwayFromZero);

        public static void AplicarADetalle(ComprobanteDetalleDTO det, bool conIgv, decimal factorIgv = FactorIgv)
        {
            var precioConIgv = Round2(det.PrecioUnitarioConIGV);
            det.PrecioUnitarioConIGV = precioConIgv;

            var totalConIgv = Round2(precioConIgv * det.Cantidad);

            if (!conIgv || factorIgv <= 1m)
            {
                det.PrecioUnitarioSinIGV = precioConIgv;
                det.TotalSinIGV = totalConIgv;
                det.IGV = 0m;
                return;
            }

            var totalSinIgv = Round2(totalConIgv / factorIgv);
            var igv = totalConIgv - totalSinIgv; // diferencia exacta: base + IGV = total

            det.PrecioUnitarioSinIGV = det.Cantidad != 0m
                ? Round2(totalSinIgv / det.Cantidad)
                : Round2(precioConIgv / factorIgv);
            det.TotalSinIGV = totalSinIgv;
            det.IGV = igv;
        }

        public static ComprobanteDetalleDTO CrearDetalle(
            int item,
            string codigoItem,
            string descripcionItem,
            string? unidadMedida,
            decimal cantidad,
            decimal precioUnitarioConIgv,
            bool conIgv)
        {
            var det = new ComprobanteDetalleDTO
            {
                Item = item,
                CodigoItem = codigoItem,
                DescripcionItem = descripcionItem,
                UnidadMedida = string.IsNullOrWhiteSpace(unidadMedida) ? "NIU" : unidadMedida,
                Cantidad = cantidad,
                PrecioUnitarioConIGV = precioUnitarioConIgv
            };
            AplicarADetalle(det, conIgv);
            return det;
        }

        /// <summary>
        /// Recalcula SubTotal/IGV desde líneas y fuerza Total al monto del ticket/BD
        /// si la diferencia es solo de centavos de redondeo.
        /// </summary>
        public static void AlinearTotalesCabecera(ComprobanteCabeceraDTO dto, decimal totalObjetivo, bool conIgv)
        {
            dto.SubTotal = Round2(dto.Detalles.Sum(d => d.TotalSinIGV));
            dto.Igv = Round2(dto.Detalles.Sum(d => d.IGV));
            var totalCalculado = Round2(dto.SubTotal + dto.Igv);

            if (totalObjetivo <= 0m)
            {
                dto.Total = totalCalculado;
                return;
            }

            var diff = Round2(totalObjetivo - totalCalculado);
            if (diff != 0m && Math.Abs(diff) <= 0.05m && dto.Detalles.Count > 0)
            {
                var last = dto.Detalles[^1];
                if (conIgv)
                {
                    // Repartir el ajuste en base e IGV para mantener proporción ~18%
                    var diffBase = Round2(diff / FactorIgv);
                    var diffIgv = diff - diffBase;
                    last.TotalSinIGV = Round2(last.TotalSinIGV + diffBase);
                    last.IGV = Round2(last.IGV + diffIgv);
                }
                else
                {
                    last.TotalSinIGV = Round2(last.TotalSinIGV + diff);
                }

                dto.SubTotal = Round2(dto.Detalles.Sum(d => d.TotalSinIGV));
                dto.Igv = Round2(dto.Detalles.Sum(d => d.IGV));
            }

            dto.Total = totalObjetivo;

            // Último seguro: SubTotal + IGV debe coincidir con PayableAmount
            var suma = Round2(dto.SubTotal + dto.Igv);
            var fix = Round2(dto.Total - suma);
            if (fix != 0m && Math.Abs(fix) <= 0.05m && dto.Detalles.Count > 0)
            {
                if (conIgv)
                    dto.Detalles[^1].IGV = Round2(dto.Detalles[^1].IGV + fix);
                else
                    dto.Detalles[^1].TotalSinIGV = Round2(dto.Detalles[^1].TotalSinIGV + fix);

                dto.SubTotal = Round2(dto.Detalles.Sum(d => d.TotalSinIGV));
                dto.Igv = Round2(dto.Detalles.Sum(d => d.IGV));
            }
        }
    }
}
