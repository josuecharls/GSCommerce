using System.Net.Http.Json;
using GSCommerce.Client.Models.SUNAT;

namespace GSCommerce.Client.Services
{
    public class ComprobantesSunatService
    {
        private readonly HttpClient _http;

        public ComprobantesSunatService(HttpClient http)
        {
            _http = http;
        }

        public async Task<ComprobantesSunatListResponse> ObtenerComprobantesAsync(
            DateTime? desde = null,
            DateTime? hasta = null,
            int? idAlmacen = null,
            string? estado = null,
            int? tipoDoc = null,
            int page = 1,
            int pageSize = 20)
        {
            var q = new List<string>
            {
                $"page={page}",
                $"pageSize={pageSize}"
            };

            // Solo yyyy-MM-dd (día calendario) para evitar desfase UTC
            if (desde.HasValue) q.Add($"desde={desde.Value:yyyy-MM-dd}");
            if (hasta.HasValue) q.Add($"hasta={hasta.Value:yyyy-MM-dd}");
            if (idAlmacen.HasValue) q.Add($"idAlmacen={idAlmacen}");
            if (!string.IsNullOrWhiteSpace(estado)) q.Add($"estado={Uri.EscapeDataString(estado)}");
            if (tipoDoc.HasValue) q.Add($"tipoDoc={tipoDoc}");

            var url = "comprobantes?" + string.Join("&", q);

            try
            {
                return await _http.GetFromJsonAsync<ComprobantesSunatListResponse>(url)
                       ?? new ComprobantesSunatListResponse();
            }
            catch
            {
                return new ComprobantesSunatListResponse();
            }
        }

        public async Task<(bool Success, string? Message)> ReenviarNotaCreditoSunatAsync(int idNc)
        {
            var response = await _http.PostAsync($"notascredito/reenviar-sunat/{idNc}", null);

            if (response.IsSuccessStatusCode)
            {
                try
                {
                    var json = await response.Content.ReadFromJsonAsync<Dictionary<string, object>>();
                    var mensaje = json?["mensaje"]?.ToString() ?? "Éxito";
                    var serie = json?["serie"]?.ToString();
                    var numero = json?["numero"]?.ToString();
                    if (!string.IsNullOrWhiteSpace(serie) && !string.IsNullOrWhiteSpace(numero)
                        && int.TryParse(numero, out var n))
                    {
                        return (true, $"{mensaje} ({serie}-{n:D8})");
                    }
                    return (true, mensaje);
                }
                catch
                {
                    return (true, "Nota de crédito enviada correctamente");
                }
            }

            var errorMsg = await response.Content.ReadAsStringAsync();
            return (false, string.IsNullOrWhiteSpace(errorMsg) ? "Error al reenviar" : errorMsg);
        }

        public class ComprobantesSunatListResponse
        {
            public List<PendienteSunatDTO> Data { get; set; } = new();
            public int TotalItems { get; set; }
            public int TotalPages { get; set; }
            public int Page { get; set; }
            public int PageSize { get; set; }
        }
    }
}
