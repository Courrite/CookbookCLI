using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Cookbook.Cli;

public record RecipeStepDto(uint Id, uint RecipeId, string Text, uint Order);
public record RecipeDto(uint Id, string Name, RecipeStepDto[] Steps);
public record CreateRecipeRequest(string Name, string[] Steps);
public record AuthRequest(string Username, string Password);
public record LoginResponse(string Token);

public class Client : IDisposable
{
    private const string SessionHeader = "X-Session-Token";

    private readonly HttpClient _http;
    private readonly string _baseUrl;
    private readonly string? _sessionFilePath;
    private string? _sessionToken;

    public string? CurrentUser { get; private set; }
    public bool IsLoggedIn => _sessionToken is not null;

    public Client(string baseUrl)
    {
        _baseUrl = baseUrl.TrimEnd('/');
        _http = new HttpClient { BaseAddress = new Uri(_baseUrl) };
        _sessionFilePath = GetSessionFilePath();
        LoadSession();
    }

    public async Task<List<RecipeDto>> SearchRecipesAsync(string query)
    {
        var results = await _http.GetFromJsonAsync<List<RecipeDto>>(
            $"/api/recipes/search?q={Uri.EscapeDataString(query)}");
        return results ?? [];
    }

    public async Task<RecipeDto?> GetRecipeAsync(uint id)
    {
        var res = await _http.GetAsync($"/api/recipes/{id}");
        if (res.StatusCode == HttpStatusCode.NotFound)
            return null;

        res.EnsureSuccessStatusCode();
        return await res.Content.ReadFromJsonAsync<RecipeDto>();
    }

    public async Task<(bool Ok, RecipeDto? Recipe, string? Error)> AddRecipeAsync(string name, string[] text)
    {
        var res = await _http.PostAsJsonAsync("/api/recipes", new CreateRecipeRequest(name, text));
        if (!res.IsSuccessStatusCode)
            return (false, null, await ReadErrorAsync(res));

        var created = await res.Content.ReadFromJsonAsync<RecipeDto>();
        return (true, created, null);
    }

    public async Task<(bool Ok, string? Error)> DeleteRecipeAsync(uint id)
    {
        var res = await _http.DeleteAsync($"/api/recipes/{id}");
        if (res.StatusCode == HttpStatusCode.NotFound)
            return (false, "Recipe not found.");
        if (!res.IsSuccessStatusCode)
            return (false, await ReadErrorAsync(res));

        return (true, null);
    }

    public async Task<(bool Ok, string? Error)> RegisterAsync(string username, string password)
    {
        var res = await _http.PostAsJsonAsync("/api/users/register", new AuthRequest(username, password));
        if (res.StatusCode == HttpStatusCode.Conflict)
            return (false, "Username already exists.");
        if (!res.IsSuccessStatusCode)
            return (false, await ReadErrorAsync(res));

        return (true, null);
    }

    public async Task<(bool Ok, string? Error)> LoginAsync(string username, string password)
    {
        var res = await _http.PostAsJsonAsync("/api/users/login", new AuthRequest(username, password));
        if (res.StatusCode == HttpStatusCode.Unauthorized)
            return (false, "Invalid credentials.");
        if (!res.IsSuccessStatusCode)
            return (false, await ReadErrorAsync(res));

        var payload = await res.Content.ReadFromJsonAsync<LoginResponse>();
        if (string.IsNullOrWhiteSpace(payload?.Token))
            return (false, "Server did not return a session token.");

        SetSession(payload.Token, username);
        return (true, null);
    }

    public async Task<(bool Ok, string? Error)> LogoutAsync()
    {
        if (!IsLoggedIn)
            return (false, "Not logged in.");

        var res = await _http.PostAsync("/api/users/logout", null);
        if (res.StatusCode == HttpStatusCode.Unauthorized)
        {
            ClearSession();
            return (false, "Session was already invalid; cleared locally.");
        }
        if (!res.IsSuccessStatusCode)
            return (false, await ReadErrorAsync(res));

        ClearSession();
        return (true, null);
    }

    public async Task<(bool Ok, string? Error)> DeleteUserAsync()
    {
        if (!IsLoggedIn)
            return (false, "Not logged in.");

        var res = await _http.DeleteAsync("/api/users/me");
        if (res.StatusCode == HttpStatusCode.Unauthorized)
        {
            ClearSession();
            return (false, "Session expired or invalid. Please log in again.");
        }
        if (!res.IsSuccessStatusCode)
            return (false, await ReadErrorAsync(res));

        ClearSession();
        return (true, null);
    }

    public async Task<(bool Ok, string? Error)> SaveRecipeAsync(uint recipeId)
    {
        if (!IsLoggedIn)
            return (false, "Not logged in. Run 'login' first.");

        var res = await _http.PostAsync($"/api/users/me/saved/{recipeId}", null);
        if (res.StatusCode == HttpStatusCode.Unauthorized)
        {
            ClearSession();
            return (false, "Session expired or invalid. Please log in again.");
        }
        if (!res.IsSuccessStatusCode)
            return (false, await ReadErrorAsync(res));

        return (true, null);
    }

    public async Task<(bool Ok, string? Error)> UnsaveRecipeAsync(uint recipeId)
    {
        if (!IsLoggedIn)
            return (false, "Not logged in. Run 'login' first.");

        var res = await _http.DeleteAsync($"/api/users/me/saved/{recipeId}");
        if (res.StatusCode == HttpStatusCode.Unauthorized)
        {
            ClearSession();
            return (false, "Session expired or invalid. Please log in again.");
        }
        if (!res.IsSuccessStatusCode)
            return (false, await ReadErrorAsync(res));

        return (true, null);
    }

    private void ApplySessionHeader(string? token, string? username)
    {
        _sessionToken = token;
        CurrentUser = token is null ? null : username;
        _http.DefaultRequestHeaders.Remove(SessionHeader);
        if (token is not null)
            _http.DefaultRequestHeaders.Add(SessionHeader, token);
    }

    private void SetSession(string token, string username)
    {
        ApplySessionHeader(token, username);
        SaveSession(token, username);
    }

    private void ClearSession()
    {
        ApplySessionHeader(null, null);
        if (_sessionFilePath is not null && File.Exists(_sessionFilePath))
        {
            try { File.Delete(_sessionFilePath); }
            catch (IOException) { }
        }
    }

    private void LoadSession()
    {
        if (_sessionFilePath is null || !File.Exists(_sessionFilePath))
            return;

        try
        {
            var saved = JsonSerializer.Deserialize<SavedSession>(File.ReadAllText(_sessionFilePath));
            if (saved is null || string.IsNullOrWhiteSpace(saved.Token))
                return;
            if (!string.Equals(saved.BaseUrl, _baseUrl, StringComparison.OrdinalIgnoreCase))
                return;

            ApplySessionHeader(saved.Token, saved.Username);
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            // Ignore unreadable or corrupt session file; user can log in again.
        }
    }

    private void SaveSession(string token, string username)
    {
        if (_sessionFilePath is null)
            return;

        string? dir = Path.GetDirectoryName(_sessionFilePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var payload = new SavedSession(token, username, _baseUrl);
        if (!OperatingSystem.IsWindows())
        {
            using var fs = new FileStream(_sessionFilePath, new FileStreamOptions
            {
                Mode = FileMode.Create,
                Access = FileAccess.Write,
                UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
            });
            JsonSerializer.Serialize(fs, payload);
        }
        else
        {
            File.WriteAllText(_sessionFilePath, JsonSerializer.Serialize(payload));
        }
    }

    private static string? GetSessionFilePath()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return string.IsNullOrWhiteSpace(appData)
            ? null
            : Path.Combine(appData, "cookbook", "session.json");
    }

    private static async Task<string> ReadErrorAsync(HttpResponseMessage res)
    {
        string body = await res.Content.ReadAsStringAsync();
        return string.IsNullOrWhiteSpace(body)
            ? $"{(int)res.StatusCode} {res.ReasonPhrase}"
            : body;
    }

    public void Dispose() => _http.Dispose();

    private sealed record SavedSession(string Token, string Username, string BaseUrl);
}