using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Net.Http.Headers;
using System.Text.Json;
using GSCommerce.Client.Models;
using Microsoft.AspNetCore.Components.Forms;

namespace GSCommerce.Client.Services
{
    public class AlmacenService
    {
        private readonly HttpClient _httpClient;

        public AlmacenService(HttpClient httpClient)
        {
            _httpClient = httpClient;
        }

        public async Task<List<AlmacenDTO>?> GetAlmacenes(bool soloActivos = true)
        {
            try
            {
                var response = await _httpClient.GetAsync($"almacen?soloActivos={(soloActivos ? "true" : "false")}");
                if (!response.IsSuccessStatusCode)
                    return new List<AlmacenDTO>();

                return await response.Content.ReadFromJsonAsync<List<AlmacenDTO>>() ?? new List<AlmacenDTO>();
            }
            catch
            {
                return new List<AlmacenDTO>();
            }
        }

        public async Task<AlmacenResponse> GetAlmacenList(int page, int pageSize, string search = "")
        {
            try
            {
                var response = await _httpClient.GetAsync($"almacen/list?page={page}&pageSize={pageSize}&search={Uri.EscapeDataString(search)}");
                if (!response.IsSuccessStatusCode)
                {
                    return new AlmacenResponse();
                }

                return await response.Content.ReadFromJsonAsync<AlmacenResponse>() ?? new AlmacenResponse();
            }
            catch
            {
                return new AlmacenResponse();
            }
        }

        public async Task<AlmacenDTO?> GetAlmacenById(int id)
        {
            try
            {
                return await _httpClient.GetFromJsonAsync<AlmacenDTO>($"almacen/{id}");
            }
            catch (HttpRequestException)
            {
                return null;
            }
        }

        public async Task<AlmacenEmisorDTO?> GetEmisorPorRuc(string ruc)
        {
            try
            {
                var response = await _httpClient.GetAsync($"almacen/emisor/{ruc}");
                if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                    return null;
                if (!response.IsSuccessStatusCode)
                    return null;
                return await response.Content.ReadFromJsonAsync<AlmacenEmisorDTO>();
            }
            catch
            {
                return null;
            }
        }

        public async Task<(bool Ok, string? Mensaje, AlmacenDTO? Data)> CreateAlmacenAsync(
            AlmacenDTO dto,
            IBrowserFile? archivoCertificado)
        {
            try
            {
                using var content = new MultipartFormDataContent();
                void Add(string name, string? value)
                {
                    if (!string.IsNullOrWhiteSpace(value))
                        content.Add(new StringContent(value), name);
                }

                Add("Nombre", dto.Nombre);
                Add("Direccion", dto.Direccion);
                Add("Dpd", dto.Dpd);
                Add("Telefono", dto.Telefono);
                Add("Celular", dto.Celular);
                Add("RazonSocial", dto.RazonSocial);
                Add("Ruc", dto.Ruc);
                Add("Ubigeo", dto.Ubigeo);
                Add("Abreviacion", dto.Abreviacion);
                Add("UsuarioSol", dto.UsuarioSol);
                Add("ClaveSol", dto.ClaveSol);
                Add("PasswordCertificado", dto.PasswordCertificado);
                Add("GreClientId", dto.GreClientId);
                Add("GreClientSecret", dto.GreClientSecret);
                Add("Moneda", dto.Moneda);
                content.Add(new StringContent(dto.EsTienda ? "true" : "false"), "EsTienda");
                content.Add(new StringContent(dto.Estado ? "true" : "false"), "Estado");
                content.Add(new StringContent(dto.AfectoIgv ? "true" : "false"), "AfectoIgv");

                if (archivoCertificado != null)
                {
                    var stream = archivoCertificado.OpenReadStream(maxAllowedSize: 10 * 1024 * 1024);
                    var streamContent = new StreamContent(stream);
                    streamContent.Headers.ContentType = new MediaTypeHeaderValue(archivoCertificado.ContentType ?? "application/octet-stream");
                    content.Add(streamContent, "ArchivoCertificado", archivoCertificado.Name);
                }

                var response = await _httpClient.PostAsync("almacen", content);
                var body = await response.Content.ReadAsStringAsync();
                if (!response.IsSuccessStatusCode)
                    return (false, ExtraerMensajeError(body) ?? $"Error {(int)response.StatusCode}", null);

                var data = JsonSerializer.Deserialize<AlmacenDTO>(body, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                return (true, null, data);
            }
            catch (Exception ex)
            {
                return (false, ex.Message, null);
            }
        }

        public async Task<(bool Ok, string? Mensaje)> UpdateAlmacen(int id, AlmacenDTO almacen)
        {
            try
            {
                var response = await _httpClient.PutAsJsonAsync($"almacen/{id}", almacen);
                if (response.IsSuccessStatusCode)
                    return (true, null);

                var body = await response.Content.ReadAsStringAsync();
                return (false, ExtraerMensajeError(body) ?? $"Error al actualizar ({(int)response.StatusCode}).");
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }

        public async Task<(bool Ok, string? Mensaje)> UpdateSunatAsync(
            int id,
            AlmacenDTO dto,
            IBrowserFile? archivoCertificado)
        {
            try
            {
                using var content = new MultipartFormDataContent();
                void Add(string name, string? value)
                {
                    if (!string.IsNullOrWhiteSpace(value))
                        content.Add(new StringContent(value), name);
                }

                Add("RazonSocial", dto.RazonSocial);
                Add("Abreviacion", dto.Abreviacion);
                Add("UsuarioSol", dto.UsuarioSol);
                Add("ClaveSol", dto.ClaveSol);
                Add("PasswordCertificado", dto.PasswordCertificado);
                Add("GreClientId", dto.GreClientId);
                Add("GreClientSecret", dto.GreClientSecret);
                content.Add(new StringContent(dto.AfectoIgv ? "true" : "false"), "AfectoIgv");

                if (archivoCertificado != null)
                {
                    var stream = archivoCertificado.OpenReadStream(maxAllowedSize: 10 * 1024 * 1024);
                    var streamContent = new StreamContent(stream);
                    streamContent.Headers.ContentType = new MediaTypeHeaderValue(archivoCertificado.ContentType ?? "application/octet-stream");
                    content.Add(streamContent, "ArchivoCertificado", archivoCertificado.Name);
                }

                var response = await _httpClient.PutAsync($"almacen/{id}/sunat", content);
                var body = await response.Content.ReadAsStringAsync();
                if (!response.IsSuccessStatusCode)
                    return (false, ExtraerMensajeError(body) ?? $"Error {(int)response.StatusCode}");

                return (true, ExtraerMensajeError(body) ?? "Credenciales SUNAT actualizadas.");
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }

        public async Task<(bool Ok, string? Mensaje)> SeedSunatCredsAsync()
        {
            try
            {
                var response = await _httpClient.PostAsync("almacen/seed-sunat-creds", null);
                var body = await response.Content.ReadAsStringAsync();
                if (!response.IsSuccessStatusCode)
                    return (false, ExtraerMensajeError(body) ?? $"Error {(int)response.StatusCode}");
                return (true, ExtraerMensajeError(body) ?? "Seed ejecutado.");
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }

        public async Task<bool> SetAlmacenEstado(int id, bool estado)
        {
            try
            {
                var response = await _httpClient.PatchAsJsonAsync($"almacen/{id}/estado", new AlmacenEstadoDTO { Estado = estado });
                return response.IsSuccessStatusCode;
            }
            catch
            {
                return false;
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

        public class AlmacenResponse
        {
            public int TotalItems { get; set; }
            public int TotalPages { get; set; }
            public List<AlmacenDTO> Data { get; set; } = new();
        }
    }
}
