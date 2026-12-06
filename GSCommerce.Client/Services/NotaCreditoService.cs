using GSCommerce.Client.Models;
using System.Net.Http.Json;

namespace GSCommerce.Client.Services
{
    public class NotaCreditoService
    {
        private readonly HttpClient _http;

        public NotaCreditoService(HttpClient http)
        {
            _http = http;
        }

        public async Task<NotaCreditoResponseDTO> EmitirNotaCreditoAsync(string tipo, NotaCreditoRegistroDTO dto)
        {
            var response = await _http.PostAsJsonAsync($"notascredito/emitir/{tipo.ToLower()}", dto);
            if (response.IsSuccessStatusCode)
            {
                return await response.Content.ReadFromJsonAsync<NotaCreditoResponseDTO>() ?? new NotaCreditoResponseDTO();
            }

            var mensaje = await response.Content.ReadAsStringAsync();
            return new NotaCreditoResponseDTO { Error = string.IsNullOrWhiteSpace(mensaje) ? "Error desconocido" : mensaje };
        }


        public async Task<List<NotaCreditoConsultaDTO>> ObtenerNotasAsync(DateTime desde, DateTime hasta, string? dniruc = null, int idAlmacen = 0)
        {
            try
            {
                var url = $"/api/notascredito/list?desde={desde:yyyy-MM-dd}&hasta={hasta:yyyy-MM-dd}";

                if (!string.IsNullOrWhiteSpace(dniruc))
                    url += $"&dniruc={dniruc}";

                if (idAlmacen > 0)
                    url += $"&idAlmacen={idAlmacen}";

                var result = await _http.GetFromJsonAsync<List<NotaCreditoConsultaDTO>>(url);
                return result ?? new();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error al listar notas de crédito: {ex.Message}");
                return new();
            }
        }
        public async Task<NotaCreditoConsultaDTO?> BuscarPorDocumentoAsync(string serie, int numero, int idAlmacen = 0, int? idTipoDocumento = null)
        {
            try
            {
                var url = $"notascredito/buscar?serie={serie}&numero={numero}";
                if (idAlmacen > 0)
                {
                    url += $"&idAlmacen={idAlmacen}";
                }
                if (idTipoDocumento.HasValue && idTipoDocumento.Value > 0)
                {
                    url += $"&idTipoDocumento={idTipoDocumento.Value}";
                }
                return await _http.GetFromJsonAsync<NotaCreditoConsultaDTO>(url);
            }
            catch
            {
                return null;
            }
        }

        public async Task<(bool Ok, byte[]? Bytes, string Error)> ObtenerPdfPorIdAsync(int idNc)
        {
            return await DescargarPdfInternoAsync($"notascredito/pdf/{idNc}");
        }

        public async Task<(bool Ok, byte[]? Bytes, string Error)> ObtenerPdfPorNumeroAsync(string serie, int numero)
        {
            return await DescargarPdfInternoAsync($"notascredito/pdf-por-numero/{Uri.EscapeDataString(serie)}/{numero}");
        }

        private async Task<(bool Ok, byte[]? Bytes, string Error)> DescargarPdfInternoAsync(string url)
        {
            try
            {
                var response = await _http.GetAsync(url);
                if (!response.IsSuccessStatusCode)
                {
                    var msg = await response.Content.ReadAsStringAsync();
                    return (false, null, string.IsNullOrWhiteSpace(msg) ? $"Error HTTP {(int)response.StatusCode}" : msg);
                }

                var bytes = await response.Content.ReadAsByteArrayAsync();
                return (true, bytes, string.Empty);
            }
            catch (Exception ex)
            {
                return (false, null, ex.Message);
            }
        }
    }
}
