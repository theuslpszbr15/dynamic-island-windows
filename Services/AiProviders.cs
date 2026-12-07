using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace DynamicIsland.Services;

/// <summary>An AI with an OpenAI-style chat API that Jarvis can think with; each one's key is kept with DPAPI.</summary>
public sealed record AiProvider(string Id, string Name, string Url, string[] Models, string KeyPattern, string KeyHint, string Signup,
    int MaxTokens);

/// <summary>
/// Groq first; Google Gemini and Cerebras are backups: when one is at its free limit (or its model is gone) the next one
/// answers. Only the providers with a saved key take part.
/// </summary>
public static class AiProviders
{
    public static readonly AiProvider Groq = new("Groq", "Groq", "https://api.groq.com/openai/v1/chat/completions",
        ["openai/gpt-oss-20b", "qwen/qwen3.8-27b", "openai/gpt-oss-120b"], @"^gsk_[A-Za-z0-9]{20,}$", "começa com gsk_", "https://console.groq.com/keys", 500);

    // the "latest" names follow Google's current models (the numbered ones are retired every few months)
    public static readonly AiProvider Gemini = new("Gemini", "Google Gemini", "https://generativelanguage.googleapis.com/v1beta/openai/chat/completions",
        ["gemini-flash-latest", "gemini-flash-lite-latest"], @"^(AIza[0-9A-Za-z_\-]{30,}|AQ\.[0-9A-Za-z_\-.]{20,})$", "começa com AIza ou AQ.",
        "https://aistudio.google.com/apikey", 1200);

    public static readonly AiProvider GitHub = new("GitHub", "GitHub Models", "https://models.github.ai/inference/chat/completions",
        ["openai/gpt-4.1-mini", "openai/gpt-4o-mini", "meta/Llama-4-Scout-17B-16E-Instruct"],
        @"^(github_pat_[A-Za-z0-9_]{20,}|gh[pousr]_[A-Za-z0-9]{30,})$", "token do GitHub: github_pat_… com a permissão Models",
        "https://github.com/settings/personal-access-tokens/new", 800);

    public static readonly AiProvider Mistral = new("Mistral", "Mistral", "https://api.mistral.ai/v1/chat/completions",
        ["mistral-small-latest", "mistral-medium-latest"], @"^[A-Za-z0-9]{32}$", "32 letras e números, plano Experiment grátis",
        "https://console.mistral.ai/api-keys", 800);

    public static readonly AiProvider OpenRouter = new("OpenRouter", "OpenRouter", "https://openrouter.ai/api/v1/chat/completions",
        ["openai/gpt-oss-20b:free", "meta-llama/llama-3.3-70b-instruct:free", "qwen/qwen3-235b-a22b:free"], @"^sk-or-v1-[A-Za-z0-9]{40,}$",
        "começa com sk-or-v1-", "https://openrouter.ai/settings/keys", 800);

    public static readonly AiProvider Cerebras = new("Cerebras", "Cerebras", "https://api.cerebras.ai/v1/chat/completions",
        ["gpt-oss-120b", "llama-3.3-70b", "qwen-3-32b"], @"^csk-[0-9A-Za-z]{20,}$", "começa com csk-", "https://cloud.cerebras.ai/platform", 800);

    public static readonly AiProvider[] All = [Groq, Gemini, GitHub, Mistral, OpenRouter, Cerebras];

    /// <summary>Tests answer for every provider without keys or internet.</summary>
    internal static IReadOnlyList<(AiProvider Provider, string Key)>? ReadyOverride;

    static string KeyFile(AiProvider p) => Path.Combine(IslandSettings.Folder, p.Id.ToLowerInvariant() + ".bin");
    static byte[] Purpose(AiProvider p) => Encoding.UTF8.GetBytes("DynamicIsland." + p.Id);

    public static bool HasKey(AiProvider p) => File.Exists(KeyFile(p));

    public static string? LoadKey(AiProvider p)
    {
        try
        {
            return File.Exists(KeyFile(p))
                ? Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(KeyFile(p)), Purpose(p), DataProtectionScope.CurrentUser))
                : null;
        }
        catch { return null; }
    }

    public static bool LooksLikeKey(AiProvider p, string key) => Regex.IsMatch(key, p.KeyPattern);

    /// <summary>Saves (or with an empty key, forgets) a key. False when it doesn't look like one of that provider's.</summary>
    public static bool SaveKey(AiProvider p, string key)
    {
        key = key.Trim().Trim('"', '\'');
        if (key.Length == 0)
        {
            try { File.Delete(KeyFile(p)); } catch { }
            return true;
        }
        if (!LooksLikeKey(p, key)) return false;
        Directory.CreateDirectory(IslandSettings.Folder);
        AtomicFile.WriteAllBytes(KeyFile(p), ProtectedData.Protect(Encoding.UTF8.GetBytes(key), Purpose(p), DataProtectionScope.CurrentUser), backup: false);
        JarvisBrain.KeyReplaced(p);
        return true;
    }

    /// <summary>The providers with a key, in the order they are tried.</summary>
    public static IReadOnlyList<(AiProvider Provider, string Key)> Ready() =>
        ReadyOverride ?? All.Select(p => (p, LoadKey(p))).Where(x => x.Item2 != null).Select(x => (x.p, x.Item2!)).ToList();

    public static bool Any => ReadyOverride is { Count: > 0 } || All.Any(HasKey);

    /// <summary>The provider a copied text is a key of (null: none).</summary>
    public static AiProvider? KeyOf(string text) => All.FirstOrDefault(p => LooksLikeKey(p, text.Trim()));

    /// <summary>Per-model settings: the reasoning models think little (the answers are short and the free caps count it).</summary>
    public static void Tune(AiProvider p, string model, System.Text.Json.Nodes.JsonObject body)
    {
        if (model.Contains("gpt-oss", StringComparison.Ordinal) || p == Gemini) body["reasoning_effort"] = "low";
    }

    /// <summary>The conversation as this provider accepts it. Gemini signs its tool calls (extra_content) and wants the
    /// signature back; calls another AI made get Google's "no signature" marker. The others refuse the unknown field.</summary>
    public static System.Text.Json.Nodes.JsonArray Messages(AiProvider p, System.Text.Json.Nodes.JsonArray messages)
    {
        var copy = (System.Text.Json.Nodes.JsonArray)messages.DeepClone();
        foreach (var call in copy.OfType<System.Text.Json.Nodes.JsonObject>()
                     .SelectMany(m => (m["tool_calls"] as System.Text.Json.Nodes.JsonArray ?? []).OfType<System.Text.Json.Nodes.JsonObject>()))
        {
            if (p != Gemini) call.Remove("extra_content");
            else if (call["extra_content"]?["google"]?["thought_signature"] == null)
                call["extra_content"] = new System.Text.Json.Nodes.JsonObject
                {
                    ["google"] = new System.Text.Json.Nodes.JsonObject { ["thought_signature"] = "skip_thought_signature_validator" },
                };
        }
        return copy;
    }
}
