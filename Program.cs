namespace Cookbook.Cli;

class Program
{
    static async Task<int> Main(string[] args)
    {
        string baseUrl = Environment.GetEnvironmentVariable("COOKBOOK_API_URL") ?? "http://localhost:5080";
        using var api = new Client(baseUrl);

        if (args.Length > 0)
            return await ExecuteCommandAsync(api, args);

        Console.WriteLine($"Connected to {baseUrl}. Type 'help' for commands, 'exit' to quit.");
        while (true)
        {
            Console.Write("\ncookbook> ");
            string? line = Console.ReadLine();
            if (line is null) break;

            var parts = SplitArgs(line);
            if (parts.Length == 0) continue;
            if (parts[0] is "exit" or "quit") break;

            await ExecuteCommandAsync(api, parts);
        }

        return 0;
    }

    static async Task<int> ExecuteCommandAsync(Client api, string[] args)
    {
        try
        {
            switch (args[0].ToLowerInvariant())
            {
                case "help":
                    PrintHelp();
                    return 0;

                case "search":
                    if (args.Length < 2)
                    {
                        Console.WriteLine("Usage: search <query>");
                        return 1;
                    }
                    string query = string.Join(' ', args.Skip(1));
                    var recipes = await api.SearchRecipesAsync(query);
                    if (recipes.Count == 0)
                    {
                        Console.WriteLine("No recipes found.");
                        return 0;
                    }
                    foreach (var r in recipes)
                        Console.WriteLine($"[{r.Id}] {r.Name}");
                    return 0;

                case "get-recipe":
                    if (args.Length < 2 || !uint.TryParse(args[1], out uint getRecipeId))
                    {
                        Console.WriteLine("Usage: get-recipe <recipeId>");
                        return 1;
                    }
                    var recipe = await api.GetRecipeAsync(getRecipeId);
                    if (recipe is null)
                    {
                        Console.WriteLine("Recipe not found.");
                        return 1;
                    }
                    Console.WriteLine($"\n[{recipe.Id}] {recipe.Name}");
                    foreach (var step in recipe.Steps.OrderBy(s => s.Order))
                    {
                        Console.WriteLine($"  {step.Order + 1}. {step.Text}");
                    }
                    return 0;

                case "add":
                    string name;
                    string[] text;
                    if (args.Length >= 3)
                    {
                        name = args[1];
                        text = [.. args.Skip(2)];
                    }
                    else
                    {
                        Console.Write("Recipe name: ");
                        name = Console.ReadLine() ?? "";
                        
                        Console.WriteLine("Recipe text (enter a blank line to finish):");
                        var textLines = new List<string>();
                        string? line;
                        while (!string.IsNullOrEmpty(line = Console.ReadLine()))
                        {
                            textLines.Add(line);
                        }
                        text = textLines.ToArray();
                    }
                    
                    var (added, created, addErr) = await api.AddRecipeAsync(name, text);
                    Console.WriteLine(added
                        ? $"Added recipe [{created?.Id}] {created?.Name}."
                        : $"Error: {addErr}");
                    return added ? 0 : 1;

                case "delete-recipe":
                    if (args.Length < 2 || !uint.TryParse(args[1], out uint delRecipeId))
                    {
                        Console.WriteLine("Usage: delete-recipe <recipeId>");
                        return 1;
                    }
                    bool deleted = await api.DeleteRecipeAsync(delRecipeId);
                    Console.WriteLine(deleted ? $"Deleted recipe {delRecipeId}." : "Failed to delete recipe.");
                    return deleted ? 0 : 1;

                case "register":
                    if (args.Length < 3)
                    {
                        Console.WriteLine("Usage: register <username> <password>");
                        return 1;
                    }
                    var (regOk, regErr) = await api.RegisterAsync(args[1], args[2]);
                    Console.WriteLine(regOk ? $"Registered '{args[1]}'." : $"Error: {regErr}");
                    return regOk ? 0 : 1;

                case "login":
                    if (args.Length < 3)
                    {
                        Console.WriteLine("Usage: login <username> <password>");
                        return 1;
                    }
                    bool loggedIn = await api.LoginAsync(args[1], args[2]);
                    Console.WriteLine(loggedIn ? "Login successful." : "Invalid credentials.");
                    return loggedIn ? 0 : 1;

                case "save":
                    if (args.Length < 3 || !uint.TryParse(args[1], out uint saveUserId) || !uint.TryParse(args[2], out uint saveRecipeId))
                    {
                        Console.WriteLine("Usage: save <userId> <recipeId>");
                        return 1;
                    }
                    var (saved, saveErr) = await api.SaveRecipeAsync(saveUserId, saveRecipeId);
                    Console.WriteLine(saved ? $"Saved recipe {saveRecipeId} for user {saveUserId}." : $"Error: {saveErr}");
                    return saved ? 0 : 1;

                case "unsave":
                    if (args.Length < 3 || !uint.TryParse(args[1], out uint unsaveUserId) || !uint.TryParse(args[2], out uint unsaveRecipeId))
                    {
                        Console.WriteLine("Usage: unsave <userId> <recipeId>");
                        return 1;
                    }
                    bool unsaved = await api.UnsaveRecipeAsync(unsaveUserId, unsaveRecipeId);
                    Console.WriteLine(unsaved ? $"Removed recipe {unsaveRecipeId} from user {unsaveUserId}." : "Failed to remove.");
                    return unsaved ? 0 : 1;

                default:
                    Console.WriteLine($"Unknown command '{args[0]}'. Type 'help' for available commands.");
                    return 1;
            }
        }
        catch (HttpRequestException ex)
        {
            Console.WriteLine($"Could not reach API server: {ex.Message}");
            return 1;
        }
    }

    static string[] SplitArgs(string input)
    {
        var result = new List<string>();
        bool inQuotes = false;
        var current = new System.Text.StringBuilder();

        foreach (char c in input.Trim())
        {
            if (c == '"') { inQuotes = !inQuotes; continue; }
            if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (current.Length > 0) { result.Add(current.ToString()); current.Clear(); }
                continue;
            }
            current.Append(c);
        }
        if (current.Length > 0) result.Add(current.ToString());
        return [.. result];
    }

    static void PrintHelp()
    {
        Console.WriteLine("""
            Commands:
              search <query>               Full-text search recipes (FTS5)
              get-recipe <id>              Get a full recipe by ID with its steps
              add [name] [text]            Add a recipe (prompts if omitted)
              delete-recipe <id>           Delete a recipe by ID
              register <user> <pass>       Create a new user account
              login <user> <pass>          Verify user credentials
              save <userId> <recipeId>     Save a recipe card to a user
              unsave <userId> <recipeId>   Remove a saved recipe card
              exit                         Quit interactive mode
            """);
    }
}