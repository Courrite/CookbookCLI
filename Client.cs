using System.Net;
using System.Net.Http.Json;

namespace Cookbook.Cli;

public record RecipeStepDto(uint Id, uint RecipeId, string Text, uint Order);
public record RecipeDto(uint Id, string Name, RecipeStepDto[] Steps);
public record CreateRecipeRequest(string Name, string[] RecipeText);
public record AuthRequest(string Username, string Password);

public class Client(string baseUrl) : IDisposable
{
    private readonly HttpClient _http = new() { BaseAddress = new Uri(baseUrl) };

    public async Task<List<RecipeDto>> SearchRecipesAsync(string query)
    {
        var results = await _http.GetFromJsonAsync<List<RecipeDto>>(
            $"/api/recipes/search?q={Uri.EscapeDataString(query)}");
        return results ?? [];
    }

    public async Task<RecipeDto?> GetRecipeAsync(uint id)
    {
        return await _http.GetFromJsonAsync<RecipeDto>($"/api/recipes/{id}");
    }

    public async Task<(bool Ok, RecipeDto? Recipe, string? Error)> AddRecipeAsync(string name, string[] text)
    {
        var res = await _http.PostAsJsonAsync("/api/recipes", new CreateRecipeRequest(name, text));
        if (!res.IsSuccessStatusCode)
            return (false, null, await res.Content.ReadAsStringAsync());

        var created = await res.Content.ReadFromJsonAsync<RecipeDto>();
        return (true, created, null);
    }

    public async Task<bool> DeleteRecipeAsync(uint id)
    {
        var res = await _http.DeleteAsync($"/api/recipes/{id}");
        return res.IsSuccessStatusCode;
    }

    public async Task<(bool Ok, string? Error)> RegisterAsync(string username, string password)
    {
        var res = await _http.PostAsJsonAsync("/api/users/register", new AuthRequest(username, password));
        if (res.StatusCode == HttpStatusCode.Conflict)
            return (false, "Username already exists.");
        if (!res.IsSuccessStatusCode)
            return (false, await res.Content.ReadAsStringAsync());

        return (true, null);
    }

    public async Task<bool> LoginAsync(string username, string password)
    {
        var res = await _http.PostAsJsonAsync("/api/users/login", new AuthRequest(username, password));
        return res.IsSuccessStatusCode;
    }

    public async Task<(bool Ok, string? Error)> SaveRecipeAsync(uint userId, uint recipeId)
    {
        var res = await _http.PostAsync($"/api/users/{userId}/saved/{recipeId}", null);
        if (!res.IsSuccessStatusCode)
            return (false, await res.Content.ReadAsStringAsync());

        return (true, null);
    }

    public async Task<bool> UnsaveRecipeAsync(uint userId, uint recipeId)
    {
        var res = await _http.DeleteAsync($"/api/users/{userId}/saved/{recipeId}");
        return res.IsSuccessStatusCode;
    }

    public void Dispose() => _http.Dispose();
}