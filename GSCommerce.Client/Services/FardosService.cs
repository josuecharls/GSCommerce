using System.Net.Http.Json;
using GSCommerce.Client.Models;

namespace GSCommerce.Client.Services;

public class FardosService
{
    private readonly HttpClient _http;

    public FardosService(HttpClient http)
    {
        _http = http;
    }

    public static string NormalizarCodigoFardo(string? raw)
    {
        var s = (raw ?? string.Empty).Trim();
        if (s.Length == 0)
            return string.Empty;

        var sep = s.IndexOfAny(['-', '_', '/']);
        if (sep > 0)
            s = s[..sep].Trim();

        return ArticuloService.NormalizarCodigoArticulo(s);
    }

    public async Task<List<FardoDTO>> ListarAsync(int idAlmacen, DateTime fecha)
    {
        var url = $"fardos?idAlmacen={idAlmacen}&fecha={fecha:yyyy-MM-dd}";
        return await _http.GetFromJsonAsync<List<FardoDTO>>(url) ?? new();
    }

    public async Task<FardoDTO?> ObtenerAsync(int id)
    {
        try
        {
            return await _http.GetFromJsonAsync<FardoDTO>($"fardos/{id}");
        }
        catch
        {
            return null;
        }
    }

    public async Task<(bool Ok, string? IdArticulo, string? Descripcion, string Mensaje)> ResolverCodigoAsync(string codigo)
    {
        try
        {
            var response = await _http.GetAsync($"fardos/resolver-codigo/{Uri.EscapeDataString(codigo)}");
            if (response.IsSuccessStatusCode)
            {
                var data = await response.Content.ReadFromJsonAsync<ResolverCodigoResponse>();
                return (true, data?.IdArticulo, data?.Descripcion, "OK");
            }

            var err = await response.Content.ReadFromJsonAsync<MensajeError>();
            return (false, null, null, err?.Mensaje ?? "Código no válido");
        }
        catch (Exception ex)
        {
            return (false, null, null, ex.Message);
        }
    }

    public async Task<(bool Ok, FardoDTO? Fardo, string Mensaje)> CrearAsync(FardoGuardarRequest req)
    {
        try
        {
            var response = await _http.PostAsJsonAsync("fardos", req);
            if (response.IsSuccessStatusCode)
            {
                var fardo = await response.Content.ReadFromJsonAsync<FardoDTO>();
                return (true, fardo, "Fardo guardado");
            }

            var err = await response.Content.ReadFromJsonAsync<MensajeError>();
            return (false, null, err?.Mensaje ?? "Error al guardar fardo");
        }
        catch (Exception ex)
        {
            return (false, null, ex.Message);
        }
    }

    public async Task<(bool Ok, FardoDTO? Fardo, string Mensaje)> ActualizarAsync(int id, FardoActualizarRequest req)
    {
        try
        {
            var response = await _http.PutAsJsonAsync($"fardos/{id}", req);
            if (response.IsSuccessStatusCode)
            {
                var fardo = await response.Content.ReadFromJsonAsync<FardoDTO>();
                return (true, fardo, "Fardo actualizado");
            }

            var err = await response.Content.ReadFromJsonAsync<MensajeError>();
            return (false, null, err?.Mensaje ?? "Error al actualizar fardo");
        }
        catch (Exception ex)
        {
            return (false, null, ex.Message);
        }
    }

    public async Task<(bool Ok, string Mensaje)> EliminarAsync(int id)
    {
        try
        {
            var response = await _http.DeleteAsync($"fardos/{id}");
            if (response.IsSuccessStatusCode)
            {
                var ok = await response.Content.ReadFromJsonAsync<MensajeError>();
                return (true, ok?.Mensaje ?? "Fardo eliminado");
            }

            var err = await response.Content.ReadFromJsonAsync<MensajeError>();
            return (false, err?.Mensaje ?? "Error al eliminar");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public async Task<(bool Ok, string Mensaje)> ConfirmarAsync(int idAlmacen, DateTime fecha)
    {
        try
        {
            var response = await _http.PostAsJsonAsync("fardos/confirmar", new FardoConfirmarRequest
            {
                IdAlmacen = idAlmacen,
                Fecha = fecha.Date
            });

            if (response.IsSuccessStatusCode)
            {
                var ok = await response.Content.ReadFromJsonAsync<MensajeError>();
                return (true, ok?.Mensaje ?? "Fardos confirmados");
            }

            var err = await response.Content.ReadFromJsonAsync<MensajeError>();
            return (false, err?.Mensaje ?? "Error al confirmar");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public async Task<FardoConsolidadoDTO?> ObtenerConsolidadoAsync(int idAlmacen, DateTime fecha)
    {
        try
        {
            var url = $"fardos/consolidado?idAlmacen={idAlmacen}&fecha={fecha:yyyy-MM-dd}";
            return await _http.GetFromJsonAsync<FardoConsolidadoDTO>(url);
        }
        catch
        {
            return null;
        }
    }

    public async Task<(bool Ok, byte[]? Bytes, string Mensaje, string FileName)> DescargarPdfAsync(int idAlmacen, DateTime fecha)
    {
        try
        {
            var url = $"fardos/pdf?idAlmacen={idAlmacen}&fecha={fecha:yyyy-MM-dd}";
            var response = await _http.GetAsync(url);
            if (!response.IsSuccessStatusCode)
            {
                var err = await response.Content.ReadFromJsonAsync<MensajeError>();
                return (false, null, err?.Mensaje ?? "Error al generar PDF", "");
            }

            var bytes = await response.Content.ReadAsByteArrayAsync();
            var fileName = response.Content.Headers.ContentDisposition?.FileName?.Trim('"')
                           ?? $"Fardos_{fecha:yyyyMMdd}.pdf";
            return (true, bytes, "OK", fileName);
        }
        catch (Exception ex)
        {
            return (false, null, ex.Message, "");
        }
    }

    private class ResolverCodigoResponse
    {
        public string? IdArticulo { get; set; }
        public string? Descripcion { get; set; }
    }

    private class MensajeError
    {
        public string? Mensaje { get; set; }
    }
}
