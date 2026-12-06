using System.Security.Cryptography.X509Certificates;
using GSCommerceAPI.Data;
using GSCommerceAPI.Models;
using Microsoft.EntityFrameworkCore;

namespace GSCommerceAPI.Services.SUNAT;

public class EmisorCertificadoInfo
{
    public string Ruc { get; init; } = string.Empty;
    public string NombreArchivo { get; init; } = string.Empty;
    public string Password { get; init; } = string.Empty;
    public string RutaCompleta { get; init; } = string.Empty;
    public string? UsuarioSol { get; init; }
    public string? ClaveSol { get; init; }
    public string? RazonSocial { get; init; }
    public string? Abreviacion { get; init; }
    public bool AfectoIgv { get; init; }
}

public class EmisorSunatService
{
    public const string PrefijoGreClientId = "GreClientId_";
    public const string PrefijoGreClientSecret = "GreClientSec_";

    private readonly SyscharlesContext _context;
    private readonly IWebHostEnvironment _env;

    public EmisorSunatService(SyscharlesContext context, IWebHostEnvironment env)
    {
        _context = context;
        _env = env;
    }

    public string CarpetaCertificados => Path.Combine(_env.ContentRootPath, "Certificados");

    public static string ClaveGreClientId(string ruc) => PrefijoGreClientId + ruc;
    public static string ClaveGreClientSecret(string ruc) => PrefijoGreClientSecret + ruc;

    public async Task<Almacen?> ObtenerAlmacenEmisorAsync(string ruc, CancellationToken ct = default)
    {
        ruc = (ruc ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(ruc))
            return null;

        return await _context.Almacens
            .AsNoTracking()
            .Where(a => a.Ruc == ruc && a.Certificado != null && a.Certificado != "")
            .OrderBy(a => a.IdAlmacen)
            .FirstOrDefaultAsync(ct)
            ?? await _context.Almacens
                .AsNoTracking()
                .Where(a => a.Ruc == ruc)
                .OrderBy(a => a.IdAlmacen)
                .FirstOrDefaultAsync(ct);
    }

    public async Task<EmisorCertificadoInfo?> ObtenerCertificadoAsync(string ruc, CancellationToken ct = default)
    {
        var almacen = await ObtenerAlmacenEmisorAsync(ruc, ct);
        if (almacen == null || string.IsNullOrWhiteSpace(almacen.Certificado))
            return null;

        var nombre = Path.GetFileName(almacen.Certificado.Trim());
        if (string.IsNullOrWhiteSpace(nombre))
            return null;

        var password = almacen.PasswordCertificado ?? string.Empty;
        var ruta = Path.Combine(CarpetaCertificados, nombre);

        return new EmisorCertificadoInfo
        {
            Ruc = (almacen.Ruc ?? ruc).Trim(),
            NombreArchivo = nombre,
            Password = password,
            RutaCompleta = ruta,
            UsuarioSol = almacen.UsuarioSol,
            ClaveSol = almacen.ClaveSol,
            RazonSocial = almacen.RazonSocial,
            Abreviacion = almacen.Abreviacion,
            AfectoIgv = almacen.AfectoIgv
        };
    }

    public async Task<(string NombreArchivo, string Password)> ObtenerCertificadoOFailAsync(string ruc, CancellationToken ct = default)
    {
        var info = await ObtenerCertificadoAsync(ruc, ct);
        if (info == null)
            throw new InvalidOperationException($"RUC {ruc} no tiene certificado digital configurado en Almacén.");

        if (!File.Exists(info.RutaCompleta))
            throw new FileNotFoundException(
                $"No se encontró el certificado '{info.NombreArchivo}' para el RUC {ruc} en la carpeta Certificados.",
                info.RutaCompleta);

        return (info.NombreArchivo, info.Password);
    }

    public async Task<(string ClientId, string ClientSecret)> ObtenerGreCredentialsAsync(string ruc, CancellationToken ct = default)
    {
        ruc = (ruc ?? string.Empty).Trim();
        var idKey = ClaveGreClientId(ruc);
        var secKey = ClaveGreClientSecret(ruc);

        var configs = await _context.Configuracions
            .AsNoTracking()
            .Where(c => c.Configuracion1 == idKey || c.Configuracion1 == secKey)
            .ToListAsync(ct);

        var clientId = configs.FirstOrDefault(c => c.Configuracion1 == idKey)?.Valor?.Trim() ?? string.Empty;
        var clientSecret = configs.FirstOrDefault(c => c.Configuracion1 == secKey)?.Valor?.Trim() ?? string.Empty;
        return (clientId, clientSecret);
    }

    public async Task UpsertGreCredentialsAsync(string ruc, string clientId, string clientSecret, CancellationToken ct = default)
    {
        ruc = ruc.Trim();
        await UpsertConfigAsync(ClaveGreClientId(ruc), clientId.Trim(), $"API GRE ClientId RUC {ruc}", ct);
        await UpsertConfigAsync(ClaveGreClientSecret(ruc), clientSecret.Trim(), $"API GRE ClientSecret RUC {ruc}", ct);
    }

    public async Task UpsertConfigAsync(string clave, string valor, string? descripcion, CancellationToken ct = default)
    {
        if (clave.Length > 30)
            throw new InvalidOperationException($"Clave de configuración supera 30 caracteres: {clave}");

        var existente = await _context.Configuracions.FirstOrDefaultAsync(c => c.Configuracion1 == clave, ct);
        if (existente == null)
        {
            _context.Configuracions.Add(new Configuracion
            {
                Configuracion1 = clave,
                Valor = valor,
                Descripcion = descripcion
            });
        }
        else
        {
            existente.Valor = valor;
            if (!string.IsNullOrWhiteSpace(descripcion))
                existente.Descripcion = descripcion;
        }
    }

    public static bool TryValidarPfx(byte[] bytes, string password, out string? error)
    {
        error = null;
        try
        {
            using var cert = new X509Certificate2(bytes, password,
                X509KeyStorageFlags.EphemeralKeySet | X509KeyStorageFlags.Exportable);
            if (!cert.HasPrivateKey)
            {
                error = "El certificado no contiene clave privada.";
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            error = $"No se pudo abrir el certificado con la contraseña indicada: {ex.Message}";
            return false;
        }
    }

    public async Task<string> GuardarCertificadoEnDiscoAsync(
        string ruc,
        IFormFile archivo,
        string password,
        CancellationToken ct = default)
    {
        ruc = ruc.Trim();
        var ext = Path.GetExtension(archivo.FileName);
        if (string.IsNullOrWhiteSpace(ext) ||
            (!ext.Equals(".p12", StringComparison.OrdinalIgnoreCase) &&
             !ext.Equals(".pfx", StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("El certificado debe ser .p12 o .pfx.");
        }

        await using var ms = new MemoryStream();
        await archivo.CopyToAsync(ms, ct);
        var bytes = ms.ToArray();

        if (!TryValidarPfx(bytes, password, out var error))
            throw new InvalidOperationException(error ?? "Certificado inválido.");

        Directory.CreateDirectory(CarpetaCertificados);
        var nombreArchivo = $"certificado{ruc}{ext.ToLowerInvariant()}";
        var ruta = Path.Combine(CarpetaCertificados, nombreArchivo);
        await File.WriteAllBytesAsync(ruta, bytes, ct);
        return nombreArchivo;
    }

    /// <summary>
    /// Alinea Certificado/PasswordCertificado y GRE Configuracion con los valores
    /// que hoy funcionan en hardcode (para no romper firma al migrar a BD).
    /// </summary>
    public async Task<(int AlmacenesActualizados, int ConfigsUpsert)> SeedCredencialesDesdeHardcodeAsync(CancellationToken ct = default)
    {
        var emisores = new (string Ruc, string Archivo, string PasswordCert, string? GreId, string? GreSec)[]
        {
            ("20611555203", "certificadoCEMAVI.p12", "agglythes123",
                "b4990969-7ea3-4b1b-bea7-8cafb613f4f7", "LIEL4xzTgh9QiO681XVyXw=="),
            ("20613191624", "certificadoFATISHOP.p12", "Fe101010",
                null, null),
            ("20611746751", "certificadoLYMARIN.p12", "Marin123",
                "3ecdb4dc-6821-4f0a-97ef-8f00446db769", "W83w/cbxzzn437lEUCGJ5g=="),
            ("20606834048", "certificadoROMAGE.p12", "Grupog2021",
                "9d0dc07e-9ca8-4f5f-b36c-70ff72f55adf", "Z1mz70La/DM55lEomU/KWw=="),
            ("20611645199", "certificadoOREMA.p12", "e9gooyd84pfzqo0y",
                "621cc98d-a2be-416c-85ea-66a32c5e22e4", "+3dlYyf3yQskr4+njEYteQ=="),
            ("20615833879", "certificadoBKD.p12", "e9gooyd84",
                "2962e016-d234-4c5c-a981-ea9dc1558207", "9K6sGUlYiqd8PI6uVorCkg=="),
        };

        var almacenesUpd = 0;
        var configs = 0;

        foreach (var e in emisores)
        {
            var filas = await _context.Almacens.Where(a => a.Ruc == e.Ruc).ToListAsync(ct);
            foreach (var a in filas)
            {
                a.Certificado = e.Archivo;
                a.PasswordCertificado = e.PasswordCert;
                almacenesUpd++;
            }

            if (!string.IsNullOrEmpty(e.GreId) && !string.IsNullOrEmpty(e.GreSec))
            {
                await UpsertGreCredentialsAsync(e.Ruc, e.GreId, e.GreSec, ct);
                configs += 2;
            }
        }

        await _context.SaveChangesAsync(ct);
        return (almacenesUpd, configs);
    }
}
