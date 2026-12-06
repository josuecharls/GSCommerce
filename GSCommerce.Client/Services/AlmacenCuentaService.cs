using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Text.Json;
using GSCommerce.Client.Models;

namespace GSCommerce.Client.Services
{
    public class AlmacenCuentaService
    {
        private readonly HttpClient _httpClient;

        public AlmacenCuentaService(HttpClient httpClient)
        {
            _httpClient = httpClient;
        }

        public async Task<List<AlmacenCuentaDTO>> GetCuentas(int idAlmacen)
        {
            try
            {
                var response = await _httpClient.GetAsync($"almacencuenta/{idAlmacen}");
                if (!response.IsSuccessStatusCode)
                {
                    Console.WriteLine($"Error GetCuentas: {(int)response.StatusCode}");
                    return new List<AlmacenCuentaDTO>();
                }

                var result = await response.Content.ReadFromJsonAsync<List<AlmacenCuentaDTO>>();
                return result ?? new List<AlmacenCuentaDTO>();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Excepción GetCuentas: {ex.Message}");
                return new List<AlmacenCuentaDTO>();
            }
        }

        public async Task<(bool Ok, string? Mensaje)> SaveCuentas(int idAlmacen, List<AlmacenCuentaDTO> cuentas)
        {
            try
            {
                var response = await _httpClient.PostAsJsonAsync($"almacencuenta/{idAlmacen}", cuentas);
                if (response.IsSuccessStatusCode)
                    return (true, null);

                var body = await response.Content.ReadAsStringAsync();
                return (false, ExtraerMensajeError(body) ?? $"Error al guardar ({(int)response.StatusCode}).");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Excepción SaveCuentas: {ex.Message}");
                return (false, ex.Message);
            }
        }

        private static string? ExtraerMensajeError(string? body)
        {
            if (string.IsNullOrWhiteSpace(body))
                return null;

            try
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("mensaje", out var mensajeProp))
                    return mensajeProp.GetString();
            }
            catch
            {
                // ignore
            }

            return body.Length <= 200 ? body : null;
        }
    }
}
