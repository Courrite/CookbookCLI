namespace Cookbook.Cli;

class Program
{
    static async Task<int> Main(string[] args)
    {
        string baseUrl = Environment.GetEnvironmentVariable("COOKBOOK_API_URL") ?? "http://localhost:5080";
        using var api = new Client(baseUrl);

        if (args.Length > 0)
            return await ExecuteCommandAsync(api, args);

        Console.WriteLine($"API target: {baseUrl}. Type 'help' for commands, 'exit' to quit.");
        if (api.IsLoggedIn)
            Console.WriteLine($"Signed in as '{api.CurrentUser}'.");

        while (true)
        {
            Console.Write(api.IsLoggedIn ? $"\ncookbook ({api.CurrentUser})> " : "\ncookbook> ");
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
                        name = args[1].Trim();
                        text = [.. args.Skip(2)];
                    }
                    else
                    {
                        if (args.Length == 2)
                        {
                            name = args[1].Trim();
                            Console.WriteLine($"Recipe name: {name}");
                        }
                        else
                        {
                            Console.Write("Recipe name: ");
                            name = (Console.ReadLine() ?? "").Trim();
                        }

                        if (string.IsNullOrWhiteSpace(name))
                        {
                            Console.WriteLine("Recipe name cannot be empty.");
                            return 1;
                        }

                        Console.WriteLine("Recipe steps (enter a blank line to finish):");
                        var textLines = new List<string>();
                        string? line;
                        while (!string.IsNullOrEmpty(line = Console.ReadLine()))
                            textLines.Add(line);
                        text = [.. textLines];
                    }

                    if (string.IsNullOrWhiteSpace(name) || text.Length == 0)
                    {
                        Console.WriteLine("Recipe name and at least one step are required.");
                        return 1;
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
                    var (deleted, delErr) = await api.DeleteRecipeAsync(delRecipeId);
                    Console.WriteLine(deleted ? $"Deleted recipe {delRecipeId}." : $"Error: {delErr}");
                    return deleted ? 0 : 1;

                case "register":
                    if (args.Length < 2)
                    {
                        Console.WriteLine("Usage: register <username> [password]");
                        return 1;
                    }
                    string regPassword = args.Length >= 3 ? args[2] : ReadPassword();
                    var (regOk, regErr) = await api.RegisterAsync(args[1], regPassword);
                    Console.WriteLine(regOk
                        ? $"Registered '{args[1]}'. Run 'login {args[1]}' to sign in."
                        : $"Error: {regErr}");
                    return regOk ? 0 : 1;

                case "login":
                    if (args.Length < 2)
                    {
                        Console.WriteLine("Usage: login <username> [password]");
                        return 1;
                    }
                    string loginPassword = args.Length >= 3 ? args[2] : ReadPassword();
                    var (loggedIn, loginErr) = await api.LoginAsync(args[1], loginPassword);
                    Console.WriteLine(loggedIn ? $"Logged in as '{args[1]}'." : $"Error: {loginErr}");
                    return loggedIn ? 0 : 1;

                case "logout":
                    var (loggedOut, logoutErr) = await api.LogoutAsync();
                    Console.WriteLine(loggedOut ? "Logged out." : $"Error: {logoutErr}");
                    return loggedOut ? 0 : 1;

                case "whoami":
                    Console.WriteLine(api.IsLoggedIn ? $"Logged in as '{api.CurrentUser}'." : "Not logged in.");
                    return 0;

                case "delete-user":
                    if (!api.IsLoggedIn)
                    {
                        Console.WriteLine("Not logged in. Run 'login' first.");
                        return 1;
                    }
                    bool skipConfirm = args.Skip(1).Any(a => a is "-y" or "--yes");
                    if (!skipConfirm)
                    {
                        Console.Write($"Delete account '{api.CurrentUser}'? This cannot be undone. [y/N]: ");
                        string? confirm = Console.ReadLine()?.Trim();
                        if (!string.Equals(confirm, "y", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(confirm, "yes", StringComparison.OrdinalIgnoreCase))
                        {
                            Console.WriteLine("Cancelled.");
                            return 0;
                        }
                    }
                    var (userDeleted, delUserErr) = await api.DeleteUserAsync();
                    Console.WriteLine(userDeleted ? "Account deleted." : $"Error: {delUserErr}");
                    return userDeleted ? 0 : 1;

                case "save":
                    if (args.Length != 2 || !uint.TryParse(args[1], out uint saveRecipeId))
                    {
                        Console.WriteLine("Usage: save <recipeId>");
                        return 1;
                    }
                    var (saved, saveErr) = await api.SaveRecipeAsync(saveRecipeId);
                    Console.WriteLine(saved ? $"Saved recipe {saveRecipeId}." : $"Error: {saveErr}");
                    return saved ? 0 : 1;

                case "unsave":
                    if (args.Length != 2 || !uint.TryParse(args[1], out uint unsaveRecipeId))
                    {
                        Console.WriteLine("Usage: unsave <recipeId>");
                        return 1;
                    }
                    var (unsaved, unsaveErr) = await api.UnsaveRecipeAsync(unsaveRecipeId);
                    Console.WriteLine(unsaved ? $"Removed recipe {unsaveRecipeId} from saved." : $"Error: {unsaveErr}");
                    return unsaved ? 0 : 1;

                default:
                    Console.WriteLine($"Unknown command '{args[0]}'. Type 'help' for available commands.");
                    return 1;
            }
        }
        catch (HttpRequestException ex) when (ex.StatusCode is not null)
        {
            Console.WriteLine($"API error ({(int)ex.StatusCode} {ex.StatusCode}): {ex.Message}");
            return 1;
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

    static string ReadPassword(string prompt = "Password: ")
    {
        Console.Write(prompt);
        if (Console.IsInputRedirected)
        {
            string input = Console.ReadLine() ?? "";
            Console.WriteLine();
            return input;
        }

        var sb = new System.Text.StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                Console.WriteLine();
                return sb.ToString();
            }
            if (key.Key == ConsoleKey.Backspace)
            {
                if (sb.Length > 0)
                {
                    sb.Length--;
                    Console.Write("\b \b");
                }
                continue;
            }
            if (!char.IsControl(key.KeyChar))
            {
                sb.Append(key.KeyChar);
                Console.Write('*');
            }
        }
    }

    static void PrintHelp()
    {
        Console.WriteLine("""
            Commands:
              search <query>               Full-text search recipes (FTS5)
              get-recipe <id>              Get a full recipe by ID with its steps
              add [name] [text...]         Add a recipe (prompts if omitted)
              delete-recipe <id>           Delete a recipe by ID
              register <user> [pass]       Create a new user account (prompts if pass omitted)
              login <user> [pass]          Sign in and save session token
              logout                       End the current session
              whoami                       Show the currently signed-in user
              delete-user [-y]             Delete the signed-in user account
              save <recipeId>              Save a recipe card to your account
              unsave <recipeId>            Remove a saved recipe card
              help                         Show this help message
              exit | quit                  Quit interactive mode
            """);
    }
}