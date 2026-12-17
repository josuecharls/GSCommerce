using Blazored.LocalStorage;
using GSCommerce.Client.Helpers;
using GSCommerce.Client.Models;
using System.IdentityModel.Tokens.Jwt;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Threading.Tasks;

namespace GSCommerce.Client.Services
{
    public class AuthService
    {
        private readonly HttpClient _httpClient;
        private readonly ILocalStorageService _localStorage;
        private ClaimsPrincipal? _currentUser;

        public AuthService(HttpClient httpClient, ILocalStorageService localStorage)
        {
            _httpClient = httpClient;
            _localStorage = localStorage;
        }

        public async Task<bool> Login(LoginRequest loginRequest)
        {
            var response = await _httpClient.PostAsJsonAsync("auth/login", loginRequest);
            if (!response.IsSuccessStatusCode)
            {
                return false;
            }

            var result = await response.Content.ReadFromJsonAsync<AuthResponse>();
            if (result != null && !string.IsNullOrEmpty(result.Token))
            {
                //Console.WriteLine($" Token recibido en AuthService: {result.Token}");

                await _localStorage.SetItemAsync("authToken", result.Token);
                await _localStorage.SetItemAsync("refreshToken", result.RefreshToken);
                _httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", result.Token);
                await _localStorage.SetItemAsync("userName", result.Nombre);
                await _localStorage.SetItemAsync("userId", result.UserId);
                await _localStorage.SetItemAsync("IdAlmacen", result.IdAlmacen);
                await _localStorage.SetItemAsync("Cargo", result.Cargo);

                return true;
            }
            return false;
        }

        public async Task<int?> GetUserAlmacenId()
        {
            return await _localStorage.GetItemAsync<int>("IdAlmacen");
        }

        public async Task Logout()
        {
            await _localStorage.RemoveItemAsync("authToken");
            await _localStorage.RemoveItemAsync("refreshToken");
            await _localStorage.RemoveItemAsync("userName");
            await _localStorage.RemoveItemAsync("userId");
            await _localStorage.RemoveItemAsync("Cargo"); // Elimina el Cargo al cerrar sesión
            _currentUser = null;
        }

        public async Task<bool> RefreshTokenAsync()
        {
            var refreshToken = await _localStorage.GetItemAsync<string>("refreshToken");
            var userId = await _localStorage.GetItemAsync<int>("userId");
            if (string.IsNullOrEmpty(refreshToken) || userId == 0)
            {
                return false;
            }

            var request = new RefreshTokenRequest { UserId = userId, RefreshToken = refreshToken };
            var response = await _httpClient.PostAsJsonAsync("auth/refresh-token", request);
            if (!response.IsSuccessStatusCode)
            {
                await Logout();
                return false;
            }

            var result = await response.Content.ReadFromJsonAsync<AuthResponse>();
            if (result != null && !string.IsNullOrEmpty(result.Token))
            {
                await _localStorage.SetItemAsync("authToken", result.Token);
                await _localStorage.SetItemAsync("refreshToken", result.RefreshToken);
                _httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", result.Token);
                await _localStorage.SetItemAsync("userName", result.Nombre);
                await _localStorage.SetItemAsync("userId", result.UserId);
                await _localStorage.SetItemAsync("IdAlmacen", result.IdAlmacen);
                await _localStorage.SetItemAsync("Cargo", result.Cargo);
                return true;
            }

            return false;
        }

        public async Task<string?> GetNombrePersonal()
        {
            var userId = await _localStorage.GetItemAsync<string>("userId");
            if (string.IsNullOrEmpty(userId))
                return null;

            try
            {
                var response = await _httpClient.GetAsync($"usuarios/info/{userId}");
                if (!response.IsSuccessStatusCode)
                    return null;

                return await response.Content.ReadAsStringAsync();
            }
            catch (Exception)
            {
                // API caída / sin red: no tumbar la UI
                return null;
            }
        }

        public async Task<bool> IsAuthenticated()
        {
            var token = await _localStorage.GetItemAsync<string>("authToken");
            return !string.IsNullOrEmpty(token);
        }

        public async Task<string?> GetUserName()
        {
            return await _localStorage.GetItemAsync<string>("userName");
        }

        public async Task<int?> GetUserId()
        {
            return await _localStorage.GetItemAsync<int>("userId");
        }

        public async Task<string?> GetUserCargo()
        {
            return await _localStorage.GetItemAsync<string>("Cargo"); // Método para obtener el Cargo del usuario
        }

        public async Task<bool> IsContadorCentralAsync()
        {
            var userId = await GetUserId();
            return ContadorCentralHelper.EsContadorCentral(userId);
        }

        private ClaimsPrincipal ParseToken(string token)
        {
            var handler = new JwtSecurityTokenHandler();
            var jwtToken = handler.ReadJwtToken(token);
            var identity = new ClaimsIdentity(jwtToken.Claims, "jwt");
            return new ClaimsPrincipal(identity);
        }

        public async Task<DatosEmisor?> ObtenerDatosEmisorAsync()
        {
            var token = await _localStorage.GetItemAsync<string>("authToken");
            if (string.IsNullOrWhiteSpace(token))
                return null;

            var request = new HttpRequestMessage(HttpMethod.Get, "ventas/emisor");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            var response = await _httpClient.SendAsync(request);

            if (response.IsSuccessStatusCode)
            {
                return await response.Content.ReadFromJsonAsync<DatosEmisor>();
            }
            else
            {
                // Opcional: log, lanzar error o retornar null
                //Console.WriteLine($"Error {response.StatusCode} al obtener emisor.");
                return null;
            }
        }
    }

    public class DatosEmisor
    {
        public string Ruc { get; set; } = string.Empty;
        public string RazonSocial { get; set; } = string.Empty;
        public string Direccion { get; set; } = string.Empty;
        public string Ubigeo { get; set; } = string.Empty;
    }

    public class LoginRequest
    {
        public required string Usuario { get; set; }
        public required string Password { get; set; }
    }

    public class AuthResponse
    {
        public required string Token { get; set; }
        public required string RefreshToken { get; set; }
        public int UserId { get; set; }
        public required string Nombre { get; set; }
        public required string Cargo { get; set; } // Se añade el Cargo en la respuesta
        public int IdAlmacen { get; set; }  // Se añade el almacen
    }

    public class RefreshTokenRequest
    {
        public int UserId { get; set; }
        public required string RefreshToken { get; set; }
    }
}