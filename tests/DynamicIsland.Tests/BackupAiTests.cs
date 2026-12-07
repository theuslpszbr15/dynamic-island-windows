using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>Groq at its free limit: a backup AI (Gemini, Cerebras) answers instead; with none left, the limit is said.</summary>
[Collection("Jarvis statics")]
public class BackupAiTests
{
    sealed class FakeAi : HttpMessageHandler
    {
        public readonly List<string> Asked = [];
        public Func<string, string, HttpResponseMessage> Answer = (_, _) => new HttpResponseMessage(HttpStatusCode.TooManyRequests);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancel))!;
            var model = body["model"]!.GetValue<string>();
            Asked.Add($"{request.RequestUri!.Host} {model}");
            return Answer(request.RequestUri.Host, model);
        }
    }

    static HttpResponseMessage Says(string text) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(new JsonObject
        {
            ["choices"] = new JsonArray { new JsonObject { ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = text } } },
        }.ToJsonString(), Encoding.UTF8, "application/json"),
    };

    static HttpResponseMessage Limit(int seconds) => new(HttpStatusCode.TooManyRequests) { Headers = { RetryAfter = new(TimeSpan.FromSeconds(seconds)) } };

    static async Task<(string Answer, FakeAi Ai)> Ask(Func<string, string, HttpResponseMessage> answer, params AiProvider[] providers)
    {
        var folder = Path.Combine(Path.GetTempPath(), "jarvis-backup-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        var ai = new FakeAi { Answer = answer };
        var http = JarvisBrain.Http;
        JarvisBrain.Http = new HttpClient(ai);
        JarvisBrain.MemoryOverride = folder;
        AiProviders.ReadyOverride = providers.Select(p => (p, "chave-falsa")).ToList();
        try
        {
            var brain = new JarvisBrain(new FeatureTests.Host(), () => "Teste");
            return (await brain.RespondAsync("oi"), ai);
        }
        finally
        {
            JarvisBrain.Http = http;
            JarvisBrain.MemoryOverride = null;
            AiProviders.ReadyOverride = null;
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public async Task GeminiAnswersWhenGroqIsAtTheLimit()
    {
        var (answer, ai) = await Ask((host, _) => host.Contains("groq") ? Limit(600) : Says("Oi! Aqui é a reserva."),
            AiProviders.Groq, AiProviders.Gemini, AiProviders.Cerebras);
        Assert.Equal("Oi! Aqui é a reserva.", answer);
        Assert.Equal("Google Gemini", JarvisBrain.LastProvider);
        // every Groq model was tried first, Cerebras wasn't needed
        Assert.Equal(["api.groq.com openai/gpt-oss-20b", "api.groq.com qwen/qwen3.8-27b", "api.groq.com openai/gpt-oss-120b",
            "generativelanguage.googleapis.com gemini-flash-latest"], ai.Asked);
    }

    [Fact]
    public async Task AnAnswerThatIsNotJsonMovesOnToTheNextAi()
    {
        // a network filter answering "OK" in GitHub's place (seen on a company network)
        var (answer, _) = await Ask((host, _) => host.Contains("groq") ? Limit(600)
                : host.Contains("github") ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("OK") }
                : Says("Respondi pela reserva."),
            AiProviders.Groq, AiProviders.GitHub, AiProviders.Mistral);
        Assert.Equal("Respondi pela reserva.", answer);
    }

    [Fact]
    public async Task ClaimingAnActionWithoutAToolGetsAnotherTry()
    {
        var calls = 0;
        var (answer, ai) = await Ask((_, _) => ++calls == 1 ? Says("Consegui o print e já marquei o erro em vermelho.")
                : Says("Ainda não tirei o print. Quer que eu tire agora?"),
            AiProviders.Groq);
        Assert.Equal("Ainda não tirei o print. Quer que eu tire agora?", answer);
        Assert.Equal(2, ai.Asked.Count);
    }

    [Fact]
    public void ReadsHowLongTheLimitLasts()
    {
        Assert.Equal(37, JarvisBrain.RetryIn("""{"error":{"details":[{"@type":"type.googleapis.com/google.rpc.RetryInfo","retryDelay": "37s"}]}}"""));
        Assert.Equal(7.5, JarvisBrain.RetryIn("Rate limit reached for model `openai/gpt-oss-20b`. Please try again in 7.5s."));
        Assert.Equal(72.3, JarvisBrain.RetryIn("Please try again in 1m12.3s. Need more tokens?")!.Value, 3);
        Assert.Null(JarvisBrain.RetryIn("{}"));
    }

    [Fact]
    public async Task SeeingTheScreenMovesOnWhenGroqIsAtTheLimit()
    {
        var ai = new FakeAi { Answer = (host, _) => host.Contains("groq") ? Limit(600) : Says("""{"acao":"concluir"}""") };
        var http = JarvisBrain.Http;
        JarvisBrain.Http = new HttpClient(ai);
        AiProviders.ReadyOverride = [(AiProviders.Groq, "chave-falsa"), (AiProviders.Gemini, "chave-falsa")];
        try
        {
            var json = await JarvisBrain.VisionJsonAsync("sistema", "o que fazer?", [1, 2, 3]);
            Assert.Equal("concluir", json?["acao"]?.GetValue<string>());
            Assert.Equal(["api.groq.com qwen/qwen3.8-27b", "api.groq.com meta-llama/llama-4-scout-17b-16e-instruct",
                "generativelanguage.googleapis.com gemini-flash-latest"], ai.Asked);
        }
        finally
        {
            JarvisBrain.Http = http;
            AiProviders.ReadyOverride = null;
        }
    }

    [Fact]
    public async Task ARevokedKeyIsAnnouncedOnceAndABackupAnswers()
    {
        var refused = new List<string>();
        void Seen(AiProvider p) => refused.Add(p.Name);
        JarvisBrain.KeyReplaced(AiProviders.Groq);
        JarvisBrain.KeyRefused += Seen;
        try
        {
            HttpResponseMessage Revoked(string host, string _) =>
                host.Contains("groq") ? new HttpResponseMessage(HttpStatusCode.Unauthorized) : Says("Respondi pela reserva.");
            var (answer, _) = await Ask(Revoked, AiProviders.Groq, AiProviders.Gemini);
            await Ask(Revoked, AiProviders.Groq, AiProviders.Gemini);
            Assert.Equal("Respondi pela reserva.", answer);
            Assert.Equal(["Groq"], refused);
            Assert.True(JarvisBrain.WasRefused(AiProviders.Groq));
            JarvisBrain.KeyReplaced(AiProviders.Groq);
            Assert.False(JarvisBrain.WasRefused(AiProviders.Groq));
        }
        finally { JarvisBrain.KeyRefused -= Seen; }
    }

    [Fact]
    public async Task ARetiredModelOrARefusedKeyMovesOnToTheNextOne()
    {
        var (answer, ai) = await Ask((host, model) => host switch
        {
            "api.groq.com" => Limit(600),
            "generativelanguage.googleapis.com" when model == "gemini-flash-latest" => new HttpResponseMessage(HttpStatusCode.NotFound),
            "generativelanguage.googleapis.com" => new HttpResponseMessage(HttpStatusCode.Forbidden),
            _ => Says("Cerebras na área."),
        }, AiProviders.Groq, AiProviders.Gemini, AiProviders.Cerebras);
        Assert.Equal("Cerebras na área.", answer);
        // after the refused key no other Gemini model is tried
        Assert.Equal(["gemini-flash-latest", "gemini-flash-lite-latest"], ai.Asked.Where(a => a.StartsWith("generativelanguage")).Select(a => a.Split(' ')[1]));
    }

    [Fact]
    public async Task EveryoneAtTheLimitSaysSo()
    {
        var (answer, ai) = await Ask((_, _) => Limit(600), AiProviders.Groq, AiProviders.Gemini);
        Assert.Contains("no limite", answer);
        Assert.Equal(AiProviders.Groq.Models.Length + AiProviders.Gemini.Models.Length, ai.Asked.Count);
    }

    [Fact]
    public void KeysAreCheckedByTheirShape()
    {
        // made-up keys built at run time, so secret scanners don't take them for real ones
        static string Fake(string prefix, int chunks) => prefix + string.Concat(Enumerable.Repeat("aB3d", chunks));
        Assert.True(AiProviders.LooksLikeKey(AiProviders.Gemini, Fake("AI" + "za", 9)));
        // Google's newer key format
        Assert.True(AiProviders.LooksLikeKey(AiProviders.Gemini, Fake("AQ" + ".", 6) + "_x-y.z"));
        Assert.False(AiProviders.LooksLikeKey(AiProviders.Gemini, Fake("gsk" + "_", 7)));
        Assert.True(AiProviders.LooksLikeKey(AiProviders.Cerebras, Fake("csk" + "-", 7)));
        Assert.True(AiProviders.LooksLikeKey(AiProviders.Groq, Fake("gsk" + "_", 7)));
        Assert.True(AiProviders.LooksLikeKey(AiProviders.GitHub, Fake("github" + "_pat_", 12)));
        Assert.False(AiProviders.LooksLikeKey(AiProviders.GitHub, "sk-or-v1-abc"));
        Assert.True(AiProviders.LooksLikeKey(AiProviders.Mistral, Fake("", 8)));
        Assert.True(AiProviders.LooksLikeKey(AiProviders.OpenRouter, Fake("sk-or" + "-v1-", 16)));
        // every provider has its own key file and its own place in the order
        Assert.Equal(AiProviders.All.Length, AiProviders.All.Select(p => p.Id).Distinct().Count());
        Assert.Same(AiProviders.Groq, AiProviders.All[0]);
        // the reasoning models think little (the free caps count the thinking)
        var body = new JsonObject();
        AiProviders.Tune(AiProviders.Cerebras, "gpt-oss-120b", body);
        Assert.Equal("low", body["reasoning_effort"]!.GetValue<string>());
        body = new JsonObject();
        AiProviders.Tune(AiProviders.Gemini, "gemini-flash-latest", body);
        Assert.Equal("low", body["reasoning_effort"]!.GetValue<string>());
        body = new JsonObject();
        AiProviders.Tune(AiProviders.Mistral, "mistral-small-latest", body);
        Assert.Null(body["reasoning_effort"]);
    }

    [Fact]
    public void GeminiGetsItsToolSignaturesBackAndTheOthersDont()
    {
        JsonObject Call(string id, JsonObject? extra = null)
        {
            var call = new JsonObject { ["id"] = id, ["type"] = "function", ["function"] = new JsonObject { ["name"] = "hora_data", ["arguments"] = "{}" } };
            if (extra != null) call["extra_content"] = extra;
            return call;
        }
        var signed = new JsonObject { ["google"] = new JsonObject { ["thought_signature"] = "abc" } };
        var messages = new JsonArray
        {
            new JsonObject { ["role"] = "user", ["content"] = "que horas são" },
            new JsonObject { ["role"] = "assistant", ["content"] = "", ["tool_calls"] = new JsonArray { Call("1", signed), Call("2") } },
        };
        var forGroq = AiProviders.Messages(AiProviders.Groq, messages);
        Assert.All(forGroq[1]!["tool_calls"]!.AsArray(), c => Assert.Null(c!["extra_content"]));
        var forGemini = AiProviders.Messages(AiProviders.Gemini, messages);
        var calls = forGemini[1]!["tool_calls"]!.AsArray();
        Assert.Equal("abc", calls[0]!["extra_content"]!["google"]!["thought_signature"]!.GetValue<string>());
        Assert.Equal("skip_thought_signature_validator", calls[1]!["extra_content"]!["google"]!["thought_signature"]!.GetValue<string>());
        // the conversation itself isn't changed
        Assert.Null(messages[1]!["tool_calls"]![1]!["extra_content"]);
    }
}
