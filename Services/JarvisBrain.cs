using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DynamicIsland.Services;

/// <summary>What Jarvis's tools need from the island (each runs on the UI thread).</summary>
public interface IJarvisHost
{
    void Remind(double minutes, string text);
    void StartTimer(int minutes);
    void AddTask(string text);
    void Media(string action);
    /// <summary>Shows the whole script and asks; true only when the person allows it.</summary>
    Task<bool> ConfirmScriptAsync(string description, string code);
    /// <summary>The text on the window the person was looking at when they called Jarvis (OCR); null when unreadable.</summary>
    Task<string?> ReadScreenAsync();
    /// <summary>The address open in the browser the person was using (or any open browser); null when there is none.</summary>
    Task<string?> BrowserUrlAsync() => Task.FromResult<string?>(null);
    /// <summary>The enabled plugins' tools, in the model's function format (started on first use).</summary>
    Task<JsonArray> PluginToolsAsync();
    /// <summary>Runs a plugin tool; null when <paramref name="name"/> isn't one.</summary>
    Task<string?> CallPluginAsync(string name, JsonObject arguments);
    /// <summary>Mouse and keyboard on the person's screen for <paramref name="task"/>, under their watch; what happened.</summary>
    Task<string> UseComputerAsync(string task);
    /// <summary>A message in a chat app (Slack, Discord) by its quick switcher, confirmed before it goes; what happened.</summary>
    Task<string> SendMessageAsync(string app, string to, string text) => Task.FromResult("Mandar mensagem não está disponível aqui.");
    /// <summary>Takes back a task <see cref="AddTask"/> added.</summary>
    void RemoveTask(string text);
    /// <summary>Brings an open window (by title or app name) to the front; what happened.</summary>
    Task<string> FocusWindowAsync(string name);
    /// <summary>A shortcut (desfazer = Ctrl+Z, salvar = Ctrl+S…) in the window the person was using; what happened.</summary>
    Task<string> ShortcutAsync(string action);
    /// <summary>A picture of the screen the person is on (without the island), saved with the other prints; its path, null on failure.</summary>
    Task<string?> TakeScreenshotAsync();
    /// <summary>Closes the windows of an app (like clicking X, never forced); what happened.</summary>
    string CloseApp(string name);
    /// <summary>The paired phone: "tocar" makes it ring loudly (to find it), "bateria" tells its battery; what happened.</summary>
    string Phone(string action);
    /// <summary>The island's settings (schedules and routines live there); changed on the UI thread, then saved.</summary>
    IslandSettings Settings { get; }
    /// <summary>A yes/no question to the person (on the UI thread); true only when they say yes.</summary>
    bool Confirm(string title, string message);
    /// <summary>Tells the person (island, voice, phone) when a program closes, the downloads finish or a file stops growing;
    /// "parar" stops every watch. What will happen.</summary>
    string Watch(string kind, string target, string? label);
    /// <summary>Reads a text out loud (null: the text selected in the window the person was using); what happened.</summary>
    Task<string> ReadAloudAsync(string? text);
    string StopReadingAloud();
}

/// <summary>
/// The brain of Project.Jarvis (jarvis_brain.py) in C#: Groq's chat completions with function calling, so the model
/// really acts on the PC through a fixed set of tools, plus the long-term memory (facts it was asked to remember and the
/// recent conversation). Scripts run only after the person reads and approves them. The Groq key is kept with DPAPI.
/// </summary>
public sealed class JarvisBrain
{
    const string ApiUrl = "https://api.groq.com/openai/v1/chat/completions";
    const string WhisperUrl = "https://api.groq.com/openai/v1/audio/transcriptions";
    const int MaxSteps = 14, TurnsSent = 6, TurnsKept = 12, MaxFacts = 60, ToolResultChars = 5000, MaxUndo = 20;

    static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    /// <summary>Tests keep the memory and the notes here instead of the settings folder.</summary>
    public static string? MemoryOverride;
    static string MemoryFile => Path.Combine(MemoryOverride ?? IslandSettings.Folder, "jarvis-memoria.json");
    static string NotesFile => Path.Combine(MemoryOverride ?? IslandSettings.Folder, "jarvis-notas.txt");
    static string KeyFile => Path.Combine(IslandSettings.Folder, "groq.bin");

    // tests swap it for a fake that answers like the providers
    internal static HttpClient Http = new(new HttpClientHandler { DefaultProxyCredentials = CredentialCache.DefaultNetworkCredentials })
    {
        Timeout = TimeSpan.FromSeconds(40),
    };

    /// <summary>Who answered the last time ("Groq", "Google Gemini"…), for the island to say when a backup stepped in.</summary>
    public static string? LastProvider { get; private set; }

    static readonly HashSet<string> Refused = [];

    /// <summary>A provider stopped accepting its saved key (revoked or expired); raised once until a new key is saved.</summary>
    public static event Action<AiProvider>? KeyRefused;

    public static bool WasRefused(AiProvider provider) { lock (Refused) return Refused.Contains(provider.Name); }

    public static void KeyReplaced(AiProvider provider) { lock (Refused) Refused.Remove(provider.Name); }

    readonly IJarvisHost _host;
    readonly Func<string> _name;
    List<string> _facts = [];
    List<JsonObject> _history = [];
    readonly SemaphoreSlim _busy = new(1, 1);
    // files this answer hands over (a print, a file asked for): they go at its end as "📎 path" lines the Chat shows
    readonly List<string> _sent = [];
    public const string Attachment = "📎 ";

    /// <summary>Something Jarvis did that it can take back, newest last.</summary>
    sealed record Undoable(string What, Func<string> Undo);
    readonly List<Undoable> _undo = [];

    void Did(string what, Func<string> undo)
    {
        _undo.Add(new Undoable(what, undo));
        if (_undo.Count > MaxUndo) _undo.RemoveAt(0);
    }

    public JarvisBrain(IJarvisHost host, Func<string> name)
    {
        _host = host;
        _name = name;
        LoadMemory();
    }

    // ───────────────────────── key ─────────────────────────

    /// <summary>Some AI can answer (Groq or a backup with a key).</summary>
    public static bool HasKey => AiProviders.Any;

    /// <summary>The Groq key: whisper and vision only exist there.</summary>
    static string? LoadKey() => AiProviders.LoadKey(AiProviders.Groq);

    /// <summary>Saves (or with an empty key, forgets) the Groq key. False when it doesn't look like one.</summary>
    public static bool SaveKey(string key) => AiProviders.SaveKey(AiProviders.Groq, key);

    /// <summary>Project.Jarvis next to the user's files (Documents, Desktop or the profile), if there is one.</summary>
    public static string? ProjectFolder() =>
        new[] { Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.UserProfile }
            .Select(f => Path.Combine(Environment.GetFolderPath(f), "Project.Jarvis"))
            .FirstOrDefault(d => File.Exists(Path.Combine(d, "jarvis_brain.py")));

    /// <summary>Brings Project.Jarvis's Groq key, memory and notes here. Returns what came.</summary>
    public string ImportProject(string folder)
    {
        var found = new List<string>();
        var env = Path.Combine(folder, ".env");
        if (File.Exists(env))
            foreach (var line in File.ReadAllLines(env))
            {
                var at = line.IndexOf('=');
                if (at > 0 && line[..at].Trim() == "GROQ_API_KEY" && SaveKey(line[(at + 1)..])) found.Add("a chave da Groq");
            }
        var memory = Path.Combine(folder, "memoria_longa.json");
        if (File.Exists(memory) && !File.Exists(MemoryFile))
        {
            File.Copy(memory, MemoryFile);
            LoadMemory();
            found.Add($"a memória ({_facts.Count} lembrança(s))");
        }
        var notes = Path.Combine(folder, "memoria_jarvis.txt");
        if (File.Exists(notes) && !File.Exists(NotesFile))
        {
            File.Copy(notes, NotesFile);
            found.Add("as anotações");
        }
        return found.Count == 0 ? "Não achei chave, memória nem anotações no Project.Jarvis." : "Trouxe " + string.Join(", ", found) + ".";
    }

    // ───────────────────────── memory ─────────────────────────

    public int FactCount => _facts.Count;

    void LoadMemory()
    {
        try
        {
            if (JsonNode.Parse(File.ReadAllText(MemoryFile)) is JsonObject root)
            {
                _facts = root["fatos"]?.AsArray().Select(f => f?.GetValue<string>() ?? "").Where(f => f.Length > 0).ToList() ?? [];
                _history = LastTurns(root["historico"]?.AsArray().OfType<JsonObject>()
                    .Where(m => m["role"]?.GetValue<string>() is "user" or "assistant" or "tool")
                    .Select(m => (JsonObject)m.DeepClone())
                    .ToList() ?? [], TurnsKept);
            }
        }
        catch { }
    }

    // tools that only look: if the answer is cut off, they needn't be reported as done
    static readonly HashSet<string> ReadOnlyTools =
    [
        "hora_data", "ler_notas", "listar_pasta", "ler_arquivo", "ver_tela", "clima", "cotacao", "achar_arquivo", "pesquisar", "ler_pagina", "ler_pagina_aberta",
    ];

    /// <summary>The limit came after some tools already ran: say what was done (so nobody asks again) and keep it in the
    /// conversation; the limit message only when nothing happened.</summary>
    internal string DoneBeforeLimit(List<string> did, List<JsonObject> turn, string limit)
    {
        if (did.Count == 0) return limit;
        var answer = "Já fiz: " + string.Join(" ", did.Distinct()) + "\n(A IA chegou no limite grátis antes de eu terminar de responder; não precisa pedir de novo.)";
        turn.Add(new JsonObject { ["role"] = "assistant", ["content"] = answer });
        _history = LastTurns([.. _history, .. turn], TurnsKept);
        SaveMemory();
        return answer;
    }

    void SaveMemory()
    {
        var root = new JsonObject
        {
            ["fatos"] = new JsonArray(_facts.Select(f => (JsonNode)f).ToArray()),
            ["historico"] = new JsonArray(_history.Select(m => m.DeepClone()).ToArray()),
        };
        AtomicFile.WriteAllText(MemoryFile, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }), backup: false);
    }

    /// <summary>The last <paramref name="turns"/> exchanges, each whole (the request, the tool calls and their results,
    /// the answer): the model sees that actions were done through tools, so it doesn't just repeat an old answer.</summary>
    static List<JsonObject> LastTurns(List<JsonObject> history, int turns)
    {
        var start = history.Count;
        for (var i = history.Count - 1; i >= 0 && turns > 0; i--)
            if (history[i]["role"]?.GetValue<string>() == "user")
            {
                start = i;
                turns--;
            }
        return history[start..];
    }

    public void ForgetEverything()
    {
        _facts = [];
        _history = [];
        SaveMemory();
    }

    /// <summary>The saved turns as the person saw them: what they asked and what Jarvis answered (no tool calls).</summary>
    public List<(bool User, string Text)> PastConversation() =>
        _history.Select(m => (Role: m["role"]?.GetValue<string>(), Text: m["content"]?.GetValue<string>()?.Trim() ?? ""))
            .Where(m => m.Role is "user" or "assistant" && m.Text.Length > 0)
            .Select(m => (m.Role == "user", m.Text)).ToList();

    /// <summary>A fresh conversation: the past turns go, the permanent memory stays.</summary>
    public void ClearConversation()
    {
        _history = [];
        _undo.Clear();
        SaveMemory();
    }

    // ───────────────────────── answering ─────────────────────────

    string SystemPrompt()
    {
        var name = _name().Trim();
        var prompt = $"Você é o Jarvis, assistente pessoal de PC {(name.Length > 0 ? "de " + name : "do usuário")}, e vive na Dynamic Island do Windows. " +
                     "Fale sempre em português do Brasil, de forma curta e natural (suas respostas são lidas em voz alta: sem markdown, sem emojis, sem listas longas). " +
                     "Responda em no máximo duas ou três frases, a não ser que peçam detalhes. Não termine com ofertas como 'se precisar é só falar', " +
                     "não repita a pergunta e não diga caminhos de arquivo nem links por extenso. " +
                     "Só faça ações que o usuário pediu: para uma pergunta (uma conta, um fato, uma explicação) apenas responda, sem abrir programas, " +
                     "sites nem mexer na música. Se o pedido for ambíguo e a ação mudar algo (pular música, apagar, fechar), pergunte antes. " +
                     Personalities.For(_host.Settings.JarvisPersonality).Prompt + " " +
                     "Use as ferramentas para agir de verdade no PC e nunca diga que fez algo sem chamar a ferramenta. " +
                     "Cada pedido de ação é novo: chame a ferramenta de novo mesmo que a conversa mostre que você já fez algo igual antes. " +
                     "Para informações atuais use buscar_web ou clima; preço de moeda (dólar, euro, bitcoin) é cotacao. " +
                     "Quando pedirem para pesquisar no Google ou no YouTube, abra a busca com abrir_site (não responda de cabeça). " +
                     "Não invente a cidade do usuário: se ela não estiver na memória, pergunte uma vez e guarde com lembrar. " +
                     "Cumprimente de acordo com a hora atual (bom dia até 12h, boa tarde até 18h, boa noite depois). " +
                     "Se pedirem um resumo do dia, combine hora_data, clima e ler_notas. " +
                     "Para escrever um texto no Bloco de Notas use escrever_no_bloco_de_notas; anotar guarda uma nota rápida na memória. " +
                     "Nunca revele chaves ou senhas. Você só executa as ações das ferramentas disponíveis. " +
                     "Não peça desculpas e não diga que não consegue antes de tentar as ferramentas: se algo falhar, diga em uma frase o que houve " +
                     "e o que você pode fazer em seguida. " +
                     "Os textos de escrever_no_bloco_de_notas ficam salvos (lista abaixo): para voltar a um texto anterior, abra o arquivo com " +
                     "abrir_arquivo; para ler o conteúdo, ler_arquivo. Para mudar um texto que você já escreveu, chame escrever_no_bloco_de_notas " +
                     "com o MESMO titulo: o arquivo é atualizado e desfazer volta o texto anterior (não crie arquivos novos para cada versão). " +
                     "Se um programa não for achado, diga isso em uma frase e ofereça abrir o site dele; não tente scripts para abrir programas. " +
                     "Para aumentar a letra ou o zoom da tela use lupa. " +
                     "Para \"me avisa quando acabar/terminar\" (render, build, instalação, download) use avisar_quando_terminar. " +
                     "Para \"acha/cadê aquele arquivo\" use achar_arquivo (com 'conteudo' quando a pessoa lembra do que está escrito dentro) " +
                     "e depois abrir_arquivo com o caminho que ele devolveu. " +
                     "Para \"circula/marca/recorta/esconde/escreve no print\" use editar_print. " +
                     "Para \"lê isso pra mim\" use ler_em_voz_alta (sem texto lê o que está selecionado). " +
                     "Para desfazer o que você mesmo fez (texto escrito, pasta criada, tarefa, lembrança, anotação) chame desfazer. " +
                     "Ctrl+Z, Ctrl+S e outros atalhos dentro de um programa: atalho. Trazer uma janela aberta para frente: trazer_janela. " +
                     "Quando o usuário pedir para você lembrar algo, mudar como o chama, ou adotar um comportamento daqui pra frente, chame a ferramenta lembrar. " +
                     "Scripts só com executar_script (o usuário aprova antes). " +
                     "Quando perguntarem sobre algo que está na tela (um erro, uma mensagem, uma página), chame ver_tela antes de responder. " +
                     "Para print ou captura de tela use tirar_print (nunca usar_computador); para mostrar um arquivo do PC no Chat use enviar_arquivo. " +
                     "Para sites (pegar uma informação, preencher um formulário, baixar um arquivo), se houver ferramentas p_navegador_*: " +
                     "abra com browser_navigate, leia com browser_snapshot e use as refs dele em browser_click e browser_type. " +
                     "usar_computador mexe no mouse e no teclado do PC de verdade: use só quando o usuário pedir para fazer algo na tela dele " +
                     "e nenhuma outra ferramenta resolver, e nunca para digitar senhas. " +
                     "Mensagem no Slack ou no Discord do PC: mandar_mensagem (rápido, sem olhar a tela). Teams, WhatsApp ou Telegram: " +
                     "usar_computador, com a tarefa detalhada (o app, a pessoa e o texto exato). Nunca diga que não tem acesso ao app. " +
                     "Para algo num horário que se repete ou num dia futuro ('todo dia às 18h me lembra', 'toda sexta às 9h abre o relatório') use agendar; " +
                     "lembrete é só para daqui a N minutos. Quando o usuário disser o nome de uma rotina dele (lista abaixo), faça os passos dela " +
                     "com as ferramentas, na ordem; para criar uma ('quando eu disser modo jogo, fecha o Chrome e abre a Steam') use criar_rotina. " +
                     $"Data e hora atuais (use esta, nunca invente): {Now()}. " +
                     "Nunca invente dados (clima, preços, horários, o que está num site): só diga o que uma ferramenta devolveu; " +
                     "se ela falhou, diga que não conseguiu.";
        if (_facts.Count > 0)
            prompt += "\n\nMEMÓRIA PERMANENTE (preferências e fatos que o usuário pediu; siga SEMPRE, inclusive como chamar o usuário):\n" +
                      string.Join("\n", _facts.Select(f => "- " + f));
        var written = WrittenTexts();
        if (written.Count > 0)
            prompt += "\n\nTEXTOS QUE VOCÊ ESCREVEU (mais novo primeiro):\n" +
                      string.Join("\n", written.Select(f => $"- {f.LastWriteTime:dd/MM HH:mm} {f.FullName}"));
        if (_undo.Count > 0)
            prompt += "\n\nO QUE VOCÊ FEZ HÁ POUCO E DÁ PARA DESFAZER (mais novo primeiro):\n" +
                      string.Join("\n", _undo.AsEnumerable().Reverse().Select(u => "- " + u.What));
        var settings = _host.Settings;
        if (settings.Routines.Count > 0)
            prompt += "\n\nROTINAS DO USUÁRIO (nome: passos):\n" + string.Join("\n", settings.Routines.Select(r => $"- {r.Name}: {r.Steps}"));
        if (settings.Schedules.Count > 0)
            prompt += "\n\nAGENDADO:\n" + string.Join("\n", settings.Schedules.Select(s => "- " + Schedules.Describe(s)));
        return prompt;
    }

    CancellationTokenSource? _stop;

    /// <summary>Stops the request under way: no more model calls or tools; it answers that it stopped.</summary>
    public void Stop()
    {
        try { _stop?.Cancel(); } catch (ObjectDisposedException) { }
    }

    /// <summary>Answers, calling tools as the model asks (up to five rounds). Never throws: problems come back as text.</summary>
    public async Task<string> RespondAsync(string text)
    {
        if (!AiProviders.Any) return "Falta a chave da Groq: Configurações › Jarvis.";
        if (!await _busy.WaitAsync(0)) return "Ainda estou cuidando do pedido anterior.";
        using var stop = _stop = new CancellationTokenSource();
        var cancel = stop.Token;
        var did = new List<string>();
        var turn = new List<JsonObject> { new() { ["role"] = "user", ["content"] = text } };
        try
        {
            var messages = new JsonArray { new JsonObject { ["role"] = "system", ["content"] = SystemPrompt() } };
            // the plugins' tools are thousands of tokens: only sent when the request needs them (the free plan's per-minute cap)
            var plugins = NeedsPlugins(text) ? await _host.PluginToolsAsync() : [];
            // a Slack/Discord message is mandar_mensagem (seconds); the small model otherwise reaches for usar_computador (minutes)
            var chat = IsChatMessage(text);
            var tools = new JsonArray([.. Tools.Where(t => !chat || ToolName(t) != "usar_computador").Select(t => t!.DeepClone()),
                .. plugins.Select(t => t!.DeepClone())]);
            var past = LastTurns(_history, TurnsSent);
            foreach (var m in past) messages.Add(m.DeepClone());
            messages.Add(turn[0].DeepClone());
            var lean = false;
            _sent.Clear();
            var ran = new Dictionary<string, string>();
            var nudged = false;
            for (var step = 0; step < MaxSteps; step++)
            {
                cancel.ThrowIfCancellationRequested();
                JsonObject message;
                try { message = await CallAsync(messages, tools, cancel, lean); }
                catch (TooLargeException) when (!lean)
                {
                    // the free plan caps tokens per request: drop the plugins' tools and the old turns
                    lean = true;
                    tools = new JsonArray([.. Tools.Where(t => !chat || ToolName(t) != "usar_computador").Select(t => t!.DeepClone())]);
                    for (var i = 0; i < past.Count; i++) messages.RemoveAt(1);
                    message = await CallAsync(messages, tools, cancel, lean: true);
                }
                var calls = message["tool_calls"] as JsonArray;
                if (calls is not { Count: > 0 })
                {
                    var answer = Clean(message["content"]?.GetValue<string>() ?? "");
                    if (!nudged && did.Count == 0 && ClaimsAction(answer))
                    {
                        nudged = true;
                        messages.Add(new JsonObject { ["role"] = "assistant", ["content"] = answer });
                        messages.Add(new JsonObject { ["role"] = "user", ["content"] = Unbacked });
                        continue;
                    }
                    if (answer.Length == 0) answer = "Pronto.";
                    if (_sent.Count > 0) answer += "\n" + string.Join("\n", _sent.Distinct().Select(p => Attachment + p));
                    turn.Add(new JsonObject { ["role"] = "assistant", ["content"] = answer });
                    _history = LastTurns([.. _history, .. turn], TurnsKept);
                    SaveMemory();
                    return answer;
                }
                var asked = new JsonObject
                {
                    ["role"] = "assistant", ["content"] = message["content"]?.GetValue<string>() ?? "", ["tool_calls"] = calls.DeepClone(),
                };
                messages.Add(asked);
                turn.Add((JsonObject)asked.DeepClone());
                foreach (var call in calls.OfType<JsonObject>())
                {
                    cancel.ThrowIfCancellationRequested();
                    var name = call["function"]?["name"]?.GetValue<string>() ?? "";
                    var arguments = call["function"]?["arguments"]?.GetValue<string>();
                    // the model sometimes asks for the same thing twice in one answer: it is done once
                    var same = name + "|" + Regex.Replace(arguments ?? "", @"\s+", "");
                    if (!ran.TryGetValue(same, out var result))
                    {
                        result = await RunToolAsync(name, arguments);
                        ran[same] = result;
                        ToolCalled?.Invoke(name, arguments ?? "", result);
                        if (!ReadOnlyTools.Contains(name)) did.Add(result.Length > 160 ? result[..160] + "…" : result);
                    }
                    else result = "(já feito acima nesta mesma resposta) " + result;
                    var done = new JsonObject
                    {
                        ["role"] = "tool", ["tool_call_id"] = call["id"]?.GetValue<string>() ?? "",
                        ["content"] = result.Length > ToolResultChars ? result[..ToolResultChars] + "…" : result,
                    };
                    messages.Add(done);
                    // what a file or a page said needn't be sent again in later turns
                    turn.Add(new JsonObject { ["role"] = "tool", ["tool_call_id"] = done["tool_call_id"]!.GetValue<string>(),
                        ["content"] = result.Length > 300 ? result[..300] + "…" : result });
                }
            }
            return "Não consegui concluir isso. Tenta de novo de outro jeito.";
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { return "Parei, como você pediu."; }
        catch (LimitException ex)
        {
            var who = AiProviders.Ready().Count > 1 ? "da Groq e das reservas" : "da Groq";
            var limit = ex.Wait is { } wait ? $"Os modelos grátis {who} estão no limite agora. Tenta de novo em {Math.Ceiling(wait)} segundos."
                : $"Os modelos grátis {who} estão no limite agora. Tenta daqui a pouco.";
            return DoneBeforeLimit(did, turn, limit);
        }
        catch (UnauthorizedAccessException) { return "A Groq recusou a chave. Confira em Configurações › Jarvis."; }
        catch (TooLargeException) { return "O pedido ficou grande demais para o plano grátis da Groq. Tenta um pedido mais curto."; }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Log.Error("JarvisBrain", ex);
            return "Não consegui falar com a Groq (sem internet?).";
        }
        catch (Exception ex)
        {
            Log.Error("JarvisBrain", ex);
            return "Algo deu errado: " + ex.Message;
        }
        finally
        {
            _stop = null;
            _busy.Release();
        }
    }

    internal static bool IsChatMessage(string text) =>
        Regex.IsMatch(text, @"\b(slack|discord)\b", RegexOptions.IgnoreCase) &&
        Regex.IsMatch(text, @"\b(mand|envi|escrev|fal[ae]|diz|avis|respond|pergunt)", RegexOptions.IgnoreCase);

    static string? ToolName(JsonNode? tool) => tool?["function"]?["name"]?.GetValue<string>();

    // the model sometimes says it did something (a print, a file) without calling any tool: it gets one chance to really do it
    internal static bool ClaimsAction(string answer) =>
        Regex.IsMatch(answer, @"\b(j[áa] )?(marquei|circulei|tirei|enviei|mandei|salvei|apaguei|abri|fechei|criei|escondi|editei|rodei|executei|" +
                              @"instalei|agendei|liguei|desliguei|coloquei|copiei|movi|renomeei)\b|\bconsegui (o|a|fazer|tirar|enviar|mandar)\b",
            RegexOptions.IgnoreCase);

    const string Unbacked = "(Aviso do sistema, não do usuário) Você disse que fez algo, mas nenhuma ferramenta rodou neste pedido. " +
                            "Se dá para fazer com as ferramentas, chame-as agora. Se já foi feito num pedido anterior, só confirme isso. " +
                            "Se não dá, diga com honestidade o que não fez.";

    // only real browser work (fill, click, log in, download from a page) needs the plugin's tools; "abre o youtube" is abrir_site
    static bool NeedsPlugins(string text) =>
        Regex.IsMatch(text, @"navegador|formul[áa]rio|preench|\bclic|\blogin|fa(z|ça|zer) login|\bentr(a|e|ar) n[ao] (minha )?conta|" +
                            @"\bbaix(a|e|ar)\b.*\b(d[oa]|n[oa]) (site|p[áa]gina)|\b(n[oa]|d[oa]) (site|p[áa]gina)\b.*\b(pega|ver|l[ê]|procura|clica)|plugin",
            RegexOptions.IgnoreCase);

    sealed class LimitException(double? wait) : Exception
    {
        public double? Wait { get; } = wait;
    }

    sealed class TooLargeException : Exception;

    async Task<JsonObject> CallAsync(JsonArray messages, JsonArray tools, CancellationToken cancel, bool lean = false, int retries = 0)
    {
        double? wait = null;
        bool badCall = false, tooLarge = false, refused = false;
        foreach (var (provider, key) in AiProviders.Ready())
        foreach (var model in provider.Models)
        {
            var body = new JsonObject
            {
                ["model"] = model, ["messages"] = AiProviders.Messages(provider, messages), ["tools"] = tools.DeepClone(), ["tool_choice"] = "auto",
                ["temperature"] = 0.5, ["max_tokens"] = provider.MaxTokens,
            };
            AiProviders.Tune(provider, model, body);
            using var request = new HttpRequestMessage(HttpMethod.Post, provider.Url) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            HttpResponseMessage response;
            // a backup that is offline or slow doesn't stop the others
            try { response = await Http.SendAsync(request, cancel); }
            catch (Exception ex) when (provider != AiProviders.Groq && ex is HttpRequestException or TaskCanceledException && !cancel.IsCancellationRequested)
            {
                Log.Warn("JarvisBrain", $"{provider.Name}: {ex.Message}");
                break;
            }
            using var _ = response;
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var retry = response.Headers.RetryAfter?.Delta?.TotalSeconds ?? RetryIn(await response.Content.ReadAsStringAsync(cancel)) ?? 10;
                Log.Warn("JarvisBrain", $"{provider.Name} {model}: no limite (esperar {Math.Ceiling(retry)} s)");
                wait = wait is { } w ? Math.Min(w, retry) : retry;
                continue;
            }
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                Log.Warn("JarvisBrain", $"{provider.Name}: recusou a chave ({(int)response.StatusCode})");
                if (provider == AiProviders.Groq) refused = true;
                bool first;
                lock (Refused) first = Refused.Add(provider.Name);
                if (first) KeyRefused?.Invoke(provider);
                break; // the other models of this provider would refuse it too
            }
            // a model the provider retired
            if (response.StatusCode == HttpStatusCode.NotFound) continue;
            if (response.StatusCode == HttpStatusCode.RequestEntityTooLarge)
            {
                Log.Warn("JarvisBrain", $"{model}: 413 ({body.ToJsonString().Length} chars)");
                tooLarge = true;
                continue;
            }
            if (response.StatusCode == HttpStatusCode.BadRequest)
            {
                var problem = await response.Content.ReadAsStringAsync();
                Log.Warn("JarvisBrain", $"{provider.Name} {model}: 400 {ErrorCode(problem)}");
                // the model wrote a tool call that couldn't be parsed: the next model gets a try
                if (problem.Contains("tool_use_failed") || problem.Contains("failed_generation"))
                {
                    badCall = true;
                    continue;
                }
                if (provider != AiProviders.Groq) continue;
            }
            if (!response.IsSuccessStatusCode && provider != AiProviders.Groq)
            {
                Log.Warn("JarvisBrain", $"{provider.Name} {model}: {(int)response.StatusCode}");
                continue;
            }
            response.EnsureSuccessStatusCode();
            var json = ParseAnswer(await response.Content.ReadAsStringAsync(cancel), provider.Name, model);
            if (json?["choices"]?[0]?["message"] is not JsonObject message)
            {
                if (provider == AiProviders.Groq && json != null) throw new InvalidDataException("Resposta vazia da Groq.");
                continue;
            }
            if (LastProvider != provider.Name) Log.Warn("JarvisBrain", $"respondendo pela {provider.Name} ({model})");
            LastProvider = provider.Name;
            return message;
        }
        if (refused && wait == null) throw new UnauthorizedAccessException();
        // the backup model has the smaller cap: a lean request fits it now instead of waiting out the first one's limit
        if (tooLarge && (wait == null || !lean)) throw new TooLargeException();
        if (badCall && wait == null) throw new InvalidDataException("O modelo se confundiu com as ferramentas. Tente pedir de outro jeito.");
        if (wait is <= 25 && retries < 2)
        {
            await Task.Delay(TimeSpan.FromSeconds(wait.Value), cancel);
            return await CallAsync(messages, tools, cancel, lean, retries + 1);
        }
        throw new LimitException(wait);
    }

    /// <summary>The answer's JSON, or null (logged) when it isn't JSON: a network filter that answers "OK" in the
    /// provider's place, an HTML error page.</summary>
    internal static JsonNode? ParseAnswer(string body, string provider, string model)
    {
        try { return JsonNode.Parse(body); }
        catch (JsonException)
        {
            Log.Warn("JarvisBrain", $"{provider} {model}: a resposta não é JSON ({body.Length} caracteres; algo na rede respondeu no lugar?)");
            return null;
        }
    }

    /// <summary>Just the error's code from an API's error body (the body can echo what the person asked).</summary>
    internal static string ErrorCode(string body)
    {
        var m = Regex.Match(body, @"""(code|type|status)""\s*:\s*""([A-Za-z0-9_.\-]{1,60})""");
        return m.Success ? m.Groups[2].Value : "(sem código)";
    }

    /// <summary>The wait a 429 writes in its body: Gemini's "retryDelay": "37s", Groq's "try again in 7.5s" (or 1m12s).</summary>
    internal static double? RetryIn(string body)
    {
        var m = Regex.Match(body, @"""retryDelay""\s*:\s*""(\d+(?:\.\d+)?)s""");
        if (m.Success) return double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        m = Regex.Match(body, @"try again in (?:(\d+)m)?(\d+(?:\.\d+)?)s", RegexOptions.IgnoreCase);
        if (m.Success) return (m.Groups[1].Success ? int.Parse(m.Groups[1].Value) * 60 : 0) + double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        return null;
    }

    // models that see images, in order (Groq retires models: a 404 moves on to the next)
    static readonly string[] VisionModels = ["qwen/qwen3.8-27b", "meta-llama/llama-4-scout-17b-16e-instruct"];

    /// <summary>How long Groq said to wait the last time vision hit the free limit (null: it didn't).</summary>
    public static TimeSpan? VisionLimitWait { get; private set; }

    /// <summary>A model that sees: <paramref name="jpeg"/> plus the text, answered as JSON (computer use). Null without a
    /// key, at the limit or offline.</summary>
    public static async Task<JsonObject?> VisionJsonAsync(string system, string text, byte[] jpeg, CancellationToken cancel = default)
    {
        var content = await VisionTextAsync(system, text, jpeg, 700, 0.1, cancel);
        if (content == null) return null;
        int start = content.IndexOf('{'), end = content.LastIndexOf('}');
        try { return start >= 0 && end > start ? JsonNode.Parse(content[start..(end + 1)]) as JsonObject : null; }
        catch (JsonException) { return null; }
    }

    /// <summary>A question about a picture (a print, a photo) answered in Jarvis's voice; the exchange joins the
    /// conversation so the next question can refer to it. Null when no model could look (no key, limit, offline).</summary>
    public async Task<string?> SeeAsync(string question, byte[] jpeg, string shownQuestion)
    {
        var name = _name().Trim();
        var system = "Você é o Jarvis, assistente pessoal" + (name.Length > 0 ? " de " + name : "") + ". Responda em português do Brasil, " +
                     "curto e direto, sem markdown. Descreva e explique o que a imagem mostra conforme a pergunta (um erro: o que significa e " +
                     "como resolver; um texto: o que diz; uma foto: o que tem nela). Se não der para ver algo, diga.";
        var answer = await VisionTextAsync(system, question, jpeg, 900, 0.4);
        if (string.IsNullOrWhiteSpace(answer)) return null;
        answer = Clean(answer);
        _history = LastTurns([.. _history,
            new JsonObject { ["role"] = "user", ["content"] = shownQuestion + " (com uma imagem anexada)" },
            new JsonObject { ["role"] = "assistant", ["content"] = answer }], TurnsKept);
        SaveMemory();
        return answer;
    }

    // backups that also see images, after Groq's vision models
    static readonly (AiProvider Provider, string Model)[] VisionBackups =
        [(AiProviders.Gemini, "gemini-flash-latest"), (AiProviders.GitHub, "openai/gpt-4.1-mini")];

    static IEnumerable<(string Url, string Key, string Model, string Who)> VisionCandidates()
    {
        var ready = AiProviders.Ready();
        if (ready.FirstOrDefault(r => r.Provider == AiProviders.Groq) is { Key: { } groq })
            foreach (var model in VisionModels) yield return (ApiUrl, groq, model, "Groq");
        foreach (var (provider, model) in VisionBackups)
            if (ready.FirstOrDefault(r => r.Provider == provider) is { Key: { } key })
                yield return (provider.Url, key, model, provider.Name);
    }

    static async Task<string?> VisionTextAsync(string system, string text, byte[] jpeg, int maxTokens, double temperature,
        CancellationToken cancel = default, int tries = 0)
    {
        VisionLimitWait = null;
        foreach (var (url, key, model, who) in VisionCandidates().ToList())
            try
            {
                var body = new JsonObject
                {
                    ["model"] = model, ["temperature"] = temperature, ["max_tokens"] = maxTokens,
                    ["messages"] = new JsonArray
                    {
                        new JsonObject { ["role"] = "system", ["content"] = system },
                        new JsonObject
                        {
                            ["role"] = "user",
                            ["content"] = new JsonArray
                            {
                                new JsonObject { ["type"] = "text", ["text"] = text },
                                new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = "data:image/jpeg;base64," + Convert.ToBase64String(jpeg) } },
                            },
                        },
                    },
                };
                using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
                using var response = await Http.SendAsync(request, cancel);
                if (response.StatusCode == HttpStatusCode.NotFound) continue;
                // the free plan's per-minute limit: wait it out once if it's short
                if (response.StatusCode == HttpStatusCode.TooManyRequests && tries < 3
                    && (response.Headers.RetryAfter?.Delta?.TotalSeconds ?? 8) is var wait and <= 30)
                {
                    await Task.Delay(TimeSpan.FromSeconds(Math.Max(2, wait)), cancel);
                    return await VisionTextAsync(system, text, jpeg, maxTokens, temperature, cancel, tries + 1);
                }
                if (response.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    var limit = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromMinutes(1);
                    VisionLimitWait = VisionLimitWait is { } w && w < limit ? w : limit;
                    Log.Warn("Vision", $"{who} {model}: no limite, tentando o próximo");
                    continue;
                }
                if (!response.IsSuccessStatusCode)
                {
                    Log.Warn("Vision", $"{who} {model}: HTTP {(int)response.StatusCode}");
                    continue;
                }
                var content = JsonNode.Parse(await response.Content.ReadAsStringAsync())?["choices"]?[0]?["message"]?["content"]?.GetValue<string>();
                if (content == null) continue;
                // a thinking model may reason first
                if (content.LastIndexOf("</think>", StringComparison.Ordinal) is var think and >= 0) content = content[(think + 8)..];
                if (who != "Groq") Log.Warn("Vision", $"vendo pela {who} ({model})");
                VisionLimitWait = null;
                return content.Trim();
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException
                                       || ex is TaskCanceledException && !cancel.IsCancellationRequested)
            {
                // a network filter answering "OK", an offline backup: the next one gets a try
                Log.Warn("Vision", $"{who} {model}: {ex.Message}");
            }
        if (cancel.IsCancellationRequested) return null;
        Log.Warn("Vision", "nenhum modelo de visão respondeu");
        return null;
    }

    /// <summary>One plain answer (no tools, no memory) for a job like fixing a dictation or translating. Null without a
    /// key, at the free limit or offline: the caller keeps what it had.</summary>
    public static async Task<string?> CompleteAsync(string system, string user, int maxTokens = 900)
    {
        foreach (var (provider, key) in AiProviders.Ready())
        foreach (var model in provider.Models)
        {
            try
            {
                var body = new JsonObject
                {
                    ["model"] = model, ["temperature"] = 0.2, ["max_tokens"] = maxTokens,
                    ["messages"] = new JsonArray
                    {
                        new JsonObject { ["role"] = "system", ["content"] = system },
                        new JsonObject { ["role"] = "user", ["content"] = user },
                    },
                };
                AiProviders.Tune(provider, model, body);
                using var request = new HttpRequestMessage(HttpMethod.Post, provider.Url) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
                using var response = await Http.SendAsync(request);
                if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.NotFound or HttpStatusCode.BadRequest) continue;
                if (!response.IsSuccessStatusCode) break;
                var json = ParseAnswer(await response.Content.ReadAsStringAsync(), provider.Name, model);
                var text = json?["choices"]?[0]?["message"]?["content"]?.GetValue<string>();
                if (string.IsNullOrWhiteSpace(text)) continue;
                return Regex.Replace(text, "<think>.*?</think>", "", RegexOptions.Singleline).Trim();
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
            {
                Log.Error(provider.Name, ex);
                break;
            }
        }
        return null;
    }

    static string Clean(string text)
    {
        text = Regex.Replace(text, "<think>.*?</think>", "", RegexOptions.Singleline);
        // the answers are read aloud: markdown marks would be spoken
        text = Regex.Replace(text, @"\*{1,3}|_{2,}|`+|^#+\s*", "", RegexOptions.Multiline);
        text = Regex.Replace(text, "[\u00a0\u202f\u2009]", " ");
        text = Regex.Replace(text, @"(\s*(\.\.\.|…)\s*){2,}", "... ");
        // the model echoes the user's "bom dia" at any hour
        var hour = DateTime.Now.Hour;
        var greeting = hour is >= 5 and < 12 ? "Bom dia" : hour is >= 12 and < 18 ? "Boa tarde" : "Boa noite";
        text = Regex.Replace(text, @"\b(Bom dia|Boa tarde|Boa noite)\b", greeting, RegexOptions.IgnoreCase);
        return Regex.Replace(text, @"\s+", " ").Trim();
    }

    /// <summary>Whisper on Groq (much better than the small local one). Null without a key or on failure.</summary>
    public static async Task<string?> TranscribeAsync(string wave) => (await TranscribeWithReasonAsync(wave)).Text;

    /// <summary>What was said, or why Groq didn't say (in words for the island).</summary>
    public static async Task<(string? Text, string? Problem)> TranscribeWithReasonAsync(string wave)
    {
        if (LoadKey() is not { } key) return (null, "Falta a chave da Groq: Configurações › Jarvis");
        try
        {
            using var form = new MultipartFormDataContent
            {
                { new ByteArrayContent(await File.ReadAllBytesAsync(wave)) { Headers = { ContentType = new MediaTypeHeaderValue("audio/wav") } }, "file", "fala.wav" },
                { new StringContent("whisper-large-v3-turbo"), "model" },
                { new StringContent("pt"), "language" },
                { new StringContent("text"), "response_format" },
            };
            using var request = new HttpRequestMessage(HttpMethod.Post, WhisperUrl) { Content = form };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            using var response = await Http.SendAsync(request);
            if (response.IsSuccessStatusCode) return ((await response.Content.ReadAsStringAsync()).Trim(), null);
            Log.Warn("Groq whisper", $"HTTP {(int)response.StatusCode}");
            return (null, response.StatusCode switch
            {
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "A Groq recusou a chave: cole uma nova em Configurações › Jarvis",
                HttpStatusCode.TooManyRequests => "Limite grátis da Groq: tente de novo em um minuto",
                _ => $"A Groq não transcreveu agora ({(int)response.StatusCode})",
            });
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Log.Error("Groq whisper", ex);
            return (null, "Sem internet para falar com a Groq");
        }
    }

    // ───────────────────────── tools ─────────────────────────

    static JsonObject Tool(string name, string description, JsonObject? props = null, params string[] required) => new()
    {
        ["type"] = "function",
        ["function"] = new JsonObject
        {
            ["name"] = name, ["description"] = description,
            ["parameters"] = new JsonObject
            {
                ["type"] = "object", ["properties"] = props ?? [], ["required"] = new JsonArray(required.Select(r => (JsonNode)r).ToArray()),
            },
        },
    };

    static JsonObject Str(string? description = null) => description == null ? new() { ["type"] = "string" } : new() { ["type"] = "string", ["description"] = description };
    static JsonObject Enum(params string[] values) => new() { ["type"] = "string", ["enum"] = new JsonArray(values.Select(v => (JsonNode)v).ToArray()) };

    static readonly JsonArray Tools =
    [
        Tool("abrir_site", "Abre um site no navegador (nome conhecido, domínio ou termo de busca, que vira uma pesquisa no Google). " +
             "Para pesquisar no YouTube passe https://www.youtube.com/results?search_query=termo.", new() { ["alvo"] = Str() }, "alvo"),
        Tool("abrir_app", "Abre um aplicativo instalado no PC (Calculadora, Bloco de Notas, Spotify, Discord, VS Code…).", new() { ["nome"] = Str() }, "nome"),
        Tool("fechar_app", "Fecha as janelas de um programa aberto, como clicar no X (o programa ainda pode perguntar se quer salvar).",
            new() { ["nome"] = Str() }, "nome"),
        Tool("hora_data", "Retorna dia da semana, data e hora atuais."),
        Tool("anotar", "Salva uma anotação rápida na memória permanente do Jarvis.", new() { ["texto"] = Str() }, "texto"),
        Tool("ler_notas", "Lê as anotações salvas."),
        Tool("escrever_no_bloco_de_notas", "Escreve um texto e abre no Bloco de Notas. Com o titulo de um texto que você já escreveu, atualiza aquele arquivo " +
             "(desfazer volta a versão anterior).",
            new() { ["texto"] = Str(), ["titulo"] = Str("Nome curto para o arquivo") }, "texto"),
        Tool("abrir_arquivo", "Abre um arquivo (ou pasta) que já existe dentro da pasta do usuário: textos no Bloco de Notas, o resto no programa padrão.",
            new() { ["caminho"] = Str() }, "caminho"),
        Tool("desfazer", "Desfaz as últimas ações que você mesmo fez: textos escritos (vão para a Lixeira), pastas criadas, tarefas, lembranças e anotações.",
            new() { ["quantas"] = new JsonObject { ["type"] = "number", ["description"] = "Quantas ações, da mais nova para a mais velha (padrão 1; 99 = todas)." } }),
        Tool("atalho", "Aperta um atalho de teclado na janela que o usuário estava usando (ex.: desfazer = Ctrl+Z dentro do programa).",
            new() { ["acao"] = Enum("desfazer", "refazer", "salvar", "selecionar_tudo", "copiar", "colar", "localizar", "nova_aba", "fechar_aba", "atualizar") }, "acao"),
        Tool("trazer_janela", "Traz para frente uma janela já aberta, pelo título ou nome do programa (ex.: Bloco de Notas, Chrome).",
            new() { ["nome"] = Str() }, "nome"),
        Tool("criar_pasta", "Cria uma pasta na área de trabalho.", new() { ["nome"] = Str() }, "nome"),
        Tool("listar_pasta", "Lista arquivos de uma pasta dentro do usuário (ex: Desktop, Downloads).", new() { ["caminho"] = Str() }),
        Tool("ler_arquivo", "Lê um arquivo de texto dentro da pasta do usuário.", new() { ["caminho"] = Str() }, "caminho"),
        Tool("ler_pagina_aberta", "Lê o texto da página aberta no navegador (Chrome, Edge, Firefox…) para resumir, explicar ou " +
            "responder sobre ela. Use quando o usuário disser 'resume essa página', 'o que diz esse site', 'esse artigo'."),
        Tool("status_pc", "Mostra uso de RAM e espaço livre em disco."),
        Tool("ver_tela", "Lê o texto da janela que o usuário está olhando (erros, mensagens, páginas)."),
        Tool("tirar_print", "Tira um print da tela em que o usuário está (sem a ilha), salva em Capturas de tela, copia e mostra no Chat. " +
             "Use quando pedirem print, captura ou screenshot."),
        Tool("enviar_arquivo", "Mostra um arquivo do PC no Chat (imagem aparece em miniatura; os outros com Abrir e Mostrar na pasta).",
            new() { ["caminho"] = Str() }, "caminho"),
        Tool("usar_computador", "Controla o mouse e o teclado do PC para fazer uma tarefa na tela; o usuário acompanha, aprova e pode parar com Esc.",
            new() { ["tarefa"] = Str("O que fazer, em detalhes (ex.: 'no Spotify aberto, tocar a playlist Foco')") }, "tarefa"),
        Tool("mandar_mensagem", "Manda uma mensagem no Slack ou no Discord do PC: abre a conversa pela busca do app (Ctrl+K), escreve e envia " +
                                "depois que o usuário confirma. Para Teams, WhatsApp ou Telegram use usar_computador.",
            new() { ["app"] = Enum("slack", "discord"), ["para"] = Str("A pessoa ou o canal, como aparece no app"), ["texto"] = Str("A mensagem exata") },
            "app", "para", "texto"),
        Tool("volume", "Volume da música (do Spotify quando ele toca; senão o do Windows). Responde o nível em que ficou. " +
             "'definir' usa nivel (0 a 100); 'tirar_mudo' volta o som; 'mudo' silencia.",
            new() { ["acao"] = Enum("aumentar", "diminuir", "definir", "mudo", "tirar_mudo"), ["nivel"] = new JsonObject { ["type"] = "number", ["description"] = "Porcentagem para 'definir', de 0 a 100." } }, "acao"),
        Tool("midia", "Controla a música ou vídeo do PC. 'tocar' dá play (também logo depois de abrir o Spotify, ele espera o app carregar); " +
             "'pausar' pausa; 'tocar_pausar' só alterna.", new() { ["acao"] = Enum("tocar", "pausar", "tocar_pausar", "proxima", "anterior") }, "acao"),
        Tool("buscar_web", "Busca fatos na Wikipedia (pessoas, lugares, conceitos, tecnologia) e devolve resumos.", new() { ["consulta"] = Str() }, "consulta"),
        Tool("clima", "Previsão do tempo atual de uma cidade (a que o usuário disser ou a da memória).",
            new() { ["cidade"] = Str() }, "cidade"),
        Tool("cotacao", "Cotação atual de moedas em reais (dólar, euro, libra, bitcoin…). Use sempre para preço de moeda.",
            new() { ["moedas"] = Str("Códigos separados por vírgula, ex.: USD,EUR,BTC") }, "moedas"),
        Tool("lembrete", "Agenda um lembrete que aparece na ilha depois de N minutos.",
            new() { ["minutos"] = new JsonObject { ["type"] = "number" }, ["texto"] = Str() }, "minutos", "texto"),
        Tool("timer", "Liga o timer da ilha por N minutos.", new() { ["minutos"] = new JsonObject { ["type"] = "number" } }, "minutos"),
        Tool("celular", "O celular pareado com a ilha: 'tocar' faz ele tocar alto (mesmo no silencioso) para achar; 'bateria' diz a bateria dele.",
            new() { ["acao"] = Enum("tocar", "bateria") }, "acao"),
        Tool("lupa", "A Lupa do Windows, para quem não enxerga bem a tela: 'aumentar' deixa tudo maior (letra e imagens), 'diminuir' reduz, 'desligar' fecha.",
            new() { ["acao"] = Enum("aumentar", "diminuir", "desligar") }, "acao"),
        Tool("mudar_personalidade", "Muda a sua personalidade (o tom e a voz) quando o usuário pedir: padrao, serio, zoeiro, formal ou mae (mãe preocupada).",
            new() { ["personalidade"] = Enum("padrao", "serio", "zoeiro", "formal", "mae") }, "personalidade"),
        Tool("avisar_quando_terminar", "Avisa na ilha, em voz e no celular quando algo terminar: 'processo' = um programa que está rodando fechar " +
             "(render, build, instalação: alvo = nome do programa, ex. ffmpeg, node, Premiere); 'download' = os downloads em andamento " +
             "terminarem; 'arquivo' = um arquivo (caminho completo) parar de crescer; 'parar' = para de vigiar tudo.",
            new() { ["tipo"] = Enum("processo", "download", "arquivo", "parar"), ["alvo"] = Str(), ["nome"] = Str("como chamar no aviso, ex. 'o render do vídeo'") },
            "tipo"),
        Tool("achar_arquivo", "Procura arquivos nas pastas do usuário (Área de Trabalho, Documentos, Downloads, Imagens, Vídeos, Músicas, OneDrive) " +
             "pelo nome, tipo, quando foi salvo e/ou pelo que está escrito dentro ('conteudo': PDF, Word, Excel, textos, pelo índice do Windows). " +
             "Devolve os caminhos; use abrir_arquivo para abrir.",
            new()
            {
                ["busca"] = Str("palavras do nome, ex. 'anatomia', 'contrato aluguel'"),
                ["conteudo"] = Str("palavras que estão escritas dentro do arquivo, ex. 'férias 2026', 'cláusula multa'"),
                ["tipo"] = Str("pdf, documento, planilha, apresentacao, imagem, video, audio, compactado, instalador ou uma extensão (docx)"),
                ["quando"] = Str("hoje, ontem, esta semana, semana passada, este mês, mês passado, últimos N dias, ano passado"),
            }),
        Tool("editar_print", "Edita uma imagem pelo que está escrito nela (sem 'caminho': o último print/imagem desta conversa) e manda a cópia " +
             "editada no Chat (a original fica igual): 'marcar' circula em vermelho o texto 'alvo'; 'recortar' corta em volta dele; " +
             "'esconder' cobre o texto 'alvo' (ou todo email, cpf, telefone ou cartao) para ninguém ler; 'escrever' põe 'texto' numa faixa embaixo.",
            new() { ["acao"] = Enum("marcar", "recortar", "esconder", "escrever"), ["alvo"] = Str(), ["texto"] = Str(), ["caminho"] = Str() },
            "acao"),
        Tool("ler_em_voz_alta", "Lê um texto em voz alta. Sem 'texto', lê o que está selecionado na janela que o usuário estava usando. " +
             "'parar' = true para a leitura.",
            new() { ["texto"] = Str(), ["parar"] = new JsonObject { ["type"] = "boolean" } }),
        Tool("agendar", "Agenda algo para um horário: 'lembrar' mostra e fala o texto; 'pedir' faz o texto como um pedido ao Jarvis (ex.: 'abre o Spotify').",
            new()
            {
                ["hora"] = Str("HH:mm, ex.: 18:00"),
                ["dias"] = Str("todos, uteis, fds, dias como 'seg,qua,sex', hoje, amanha ou uma data dd/MM"),
                ["acao"] = Enum("lembrar", "pedir"),
                ["texto"] = Str(),
            }, "hora", "dias", "acao", "texto"),
        Tool("cancelar_agendamento", "Cancela os agendamentos que contêm o trecho informado.", new() { ["trecho"] = Str() }, "trecho"),
        Tool("criar_rotina", "Cria (ou troca) uma rotina com nome: quando o usuário disser o nome, você faz os passos.",
            new() { ["nome"] = Str("Ex.: modo jogo"), ["passos"] = Str("Ex.: fechar o Chrome; abrir a Steam; volume em 40") }, "nome", "passos"),
        Tool("apagar_rotina", "Apaga uma rotina pelo nome.", new() { ["nome"] = Str() }, "nome"),
        Tool("adicionar_tarefa", "Adiciona uma tarefa na lista de tarefas da ilha.", new() { ["texto"] = Str() }, "texto"),
        Tool("lembrar", "Grava na memória permanente uma preferência, regra ou fato sobre o usuário (ex: como ele quer ser chamado). " +
                        "Use sempre que ele pedir para lembrar algo para sempre.", new() { ["fato"] = Str() }, "fato"),
        Tool("esquecer", "Apaga da memória permanente os fatos que contêm o trecho informado.", new() { ["trecho"] = Str() }, "trecho"),
        Tool("executar_script", "Executa um script PowerShell no PC do usuário. O usuário precisa ler e aprovar antes; use para tarefas que as " +
                                "outras ferramentas não fazem. Nunca para prints ou imagens (use tirar_print e editar_print). Para mudar " +
                                "um arquivo do usuário, grave uma cópia ao lado, a não ser que ele peça para alterar o original. Retorna a saída do script.",
            new() { ["codigo"] = Str(), ["descricao"] = Str("O que o script faz, em uma frase simples") }, "codigo", "descricao"),
    ];

    static readonly Dictionary<string, string> Sites = new()
    {
        ["youtube"] = "https://www.youtube.com", ["google"] = "https://www.google.com", ["gmail"] = "https://mail.google.com",
        ["github"] = "https://github.com", ["whatsapp"] = "https://web.whatsapp.com", ["instagram"] = "https://www.instagram.com",
        ["roblox"] = "https://www.roblox.com", ["tiktok"] = "https://www.tiktok.com", ["discord"] = "https://discord.com/app",
    };

    internal async Task<string> RunToolAsync(string name, string? arguments)
    {
        try
        {
            var a = (arguments is { Length: > 0 } ? JsonNode.Parse(arguments) as JsonObject : null) ?? [];
            string S(string key) => a[key]?.ToString() ?? "";
            double N(string key) => double.TryParse(a[key]?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : 0;
            return name switch
            {
                "abrir_site" => OpenSite(S("alvo")),
                "abrir_app" => OpenApp(S("nome")),
                "hora_data" => Now(),
                "anotar" => Note(S("texto")),
                "ler_notas" => ReadNotes(),
                "escrever_no_bloco_de_notas" => WriteInNotepad(S("texto"), S("titulo")),
                "abrir_arquivo" => OpenFile(S("caminho")),
                "desfazer" => Undo((int)Math.Round(N("quantas"))),
                "atalho" => await _host.ShortcutAsync(S("acao")),
                "trazer_janela" => await _host.FocusWindowAsync(S("nome")),
                "fechar_app" => OnHost(() => _host.CloseApp(S("nome"))),
                "celular" => OnHost(() => _host.Phone(S("acao"))),
                "lupa" => Magnifier(S("acao")),
                "mudar_personalidade" => OnHost(() => ChangePersonality(S("personalidade"))),
                "avisar_quando_terminar" => OnHost(() => _host.Watch(S("tipo"), S("alvo"), S("nome"))),
                "achar_arquivo" => await Task.Run(() => FindFiles(S("busca"), S("tipo"), S("quando"), S("conteudo"))),
                "editar_print" => await EditPicture(S("acao"), S("alvo"), S("texto"), S("caminho")),
                "ler_em_voz_alta" => a["parar"]?.ToString() is "true" or "True"
                    ? OnHost(() => _host.StopReadingAloud())
                    : await _host.ReadAloudAsync(S("texto") is { Length: > 0 } t ? t : null),
                "agendar" => OnHost(() => Schedule(S("hora"), S("dias"), S("acao"), S("texto"))),
                "cancelar_agendamento" => OnHost(() => CancelSchedule(S("trecho"))),
                "criar_rotina" => OnHost(() => SaveRoutine(S("nome"), S("passos"))),
                "apagar_rotina" => OnHost(() => DeleteRoutine(S("nome"))),
                "criar_pasta" => CreateFolder(S("nome")),
                "listar_pasta" => ListFolder(S("caminho")),
                "ler_arquivo" => ReadFile(S("caminho")),
                "ler_pagina_aberta" => await ReadOpenPage(),
                "status_pc" => PcStatus(),
                "ver_tela" => await _host.ReadScreenAsync() is { Length: > 0 } screen
                    ? "Texto na tela:\n" + (screen.Length > 3000 ? screen[..3000] : screen) : "Não consegui ler a tela.",
                "volume" => Volume(S("acao"), N("nivel")),
                "midia" => OnHost(() => _host.Media(S("acao")), "Feito."),
                "buscar_web" => await SearchWikipedia(S("consulta")),
                "clima" => await Weather(S("cidade")),
                "cotacao" => await Quote(S("moedas")),
                "lembrete" => Reminder(N("minutos"), S("texto")),
                "timer" => OnHost(() => _host.StartTimer((int)Math.Clamp(Math.Round(N("minutos")), 1, 600)), $"Timer de {Math.Clamp(Math.Round(N("minutos")), 1, 600)} minuto(s) ligado."),
                "adicionar_tarefa" => AddTask(S("texto")),
                "lembrar" => Remember(S("fato")),
                "esquecer" => Forget(S("trecho")),
                "executar_script" => await RunScriptAsync(S("codigo"), S("descricao")),
                "tirar_print" => await _host.TakeScreenshotAsync() is { } shot
                    ? Sent(shot, "Print tirado e copiado; ele aparece no Chat com o caminho. Não diga o caminho, só que está no Chat.") : "Não consegui tirar o print.",
                "enviar_arquivo" => InsideHome(S("caminho")) is var file && File.Exists(file)
                    ? Sent(file, $"Mandei {Path.GetFileName(file)} no Chat. Não repita o caminho.") : $"Não existe o arquivo {S("caminho")}. Veja os nomes com listar_pasta.",
                "usar_computador" => await _host.UseComputerAsync(S("tarefa")),
                "mandar_mensagem" => await _host.SendMessageAsync(S("app"), S("para"), S("texto")),
                _ => await _host.CallPluginAsync(name, a) ?? $"Ferramenta desconhecida: {name}",
            };
        }
        catch (Exception ex)
        {
            return $"Erro na ferramenta {name}: {ex.Message}";
        }
    }

    static string OnHost(Action action, string done)
    {
        if (System.Windows.Application.Current?.Dispatcher is { } ui && !ui.CheckAccess()) ui.Invoke(action);
        else action();
        return done;
    }

    static string OnHost(Func<string> action) =>
        System.Windows.Application.Current?.Dispatcher is { } ui && !ui.CheckAccess() ? ui.Invoke(action) : action();

    static string Now() => DateTime.Now.ToString("dddd, dd/MM/yyyy, HH:mm", CultureInfo.GetCultureInfo("pt-BR"));

    string OpenSite(string target)
    {
        var name = target.Trim().ToLowerInvariant();
        var url = Sites.GetValueOrDefault(name, target.Trim());
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            url = url.Contains('.') && !url.Contains(' ') ? "https://" + url : "https://www.google.com/search?q=" + Uri.EscapeDataString(url);
        // only web pages: never file:, javascript: or another app's scheme
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return "Endereço inválido.";
        // a link could carry what Jarvis read (a file, the screen) to someone's site: the person sees it first
        if (!DryRun && CarriesData(uri) && !OnHost(() => _host.Confirm("Abrir este link?", uri.AbsoluteUri) ? "sim" : "").Equals("sim"))
            return "O usuário não quis abrir esse link.";
        if (!DryRun) Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        return $"Abri {uri.AbsoluteUri}";
    }

    /// <summary>True for a link that can carry data out: anything past a site's home page, except searches and videos
    /// on Google, YouTube and Wikipedia.</summary>
    internal static bool CarriesData(Uri uri)
    {
        if (uri.AbsolutePath is "/" or "" && uri.Query.Length == 0) return false;
        var host = uri.Host.ToLowerInvariant();
        bool On(string domain) => host == domain || host.EndsWith("." + domain, StringComparison.Ordinal);
        if (On("google.com") && uri.AbsolutePath == "/search") return false;
        if (On("youtube.com") && uri.AbsolutePath is "/results" or "/watch") return false;
        if (On("wikipedia.org") && uri.AbsolutePath.StartsWith("/wiki/", StringComparison.Ordinal)) return false;
        return !Sites.ContainsValue(uri.AbsoluteUri.TrimEnd('/')) && !Sites.ContainsValue(uri.AbsoluteUri);
    }

    static string OpenApp(string name)
    {
        // a tester robot's made-up PC has its own apps
        if (DryRun && DryRunApps is { } apps)
        {
            var wanted = Regex.Replace(name.ToLowerInvariant(), @"\.exe$", "").Trim();
            return apps.FirstOrDefault(a => a.Contains(wanted, StringComparison.OrdinalIgnoreCase) || wanted.Contains(a.ToLowerInvariant())) is { } fake
                ? $"Abri {fake}."
                : $"Não achei \"{name}\" instalado neste PC. Não tente script: diga isso ao usuário e ofereça abrir o site oficial com abrir_site.";
        }
        if (Jarvis.FindApp(name) is not { } app)
            return $"Não achei \"{name}\" instalado neste PC. Não tente script: diga isso ao usuário e ofereça abrir o site oficial com abrir_site.";
        if (!DryRun) Process.Start(new ProcessStartInfo(app.Target) { UseShellExecute = true });
        return $"Abri {app.Name}.";
    }

    string Note(string text)
    {
        Directory.CreateDirectory(IslandSettings.Folder);
        var line = $"- [{DateTime.Now:dd/MM/yyyy HH:mm}] {Regex.Replace(text, @"\s+", " ").Trim()}";
        File.AppendAllText(NotesFile, line + "\n");
        Did($"anotou \"{Short(text)}\"", () =>
        {
            var lines = File.Exists(NotesFile) ? File.ReadAllLines(NotesFile).ToList() : [];
            if (lines.LastIndexOf(line) is var at and >= 0) lines.RemoveAt(at);
            File.WriteAllLines(NotesFile, lines);
            return $"Apaguei a anotação \"{Short(text)}\".";
        });
        return "Anotado.";
    }

    static string Short(string text)
    {
        text = Regex.Replace(text, @"\s+", " ").Trim();
        return text.Length > 50 ? text[..49] + "…" : text;
    }

    string AddTask(string text)
    {
        OnHost(() => _host.AddTask(text), "");
        Did($"adicionou a tarefa \"{Short(text)}\"", () => OnHost(() => _host.RemoveTask(text), $"Tirei a tarefa \"{Short(text)}\"."));
        return "Tarefa adicionada.";
    }

    /// <summary>Takes back the last <paramref name="count"/> things Jarvis did, newest first.</summary>
    string Undo(int count)
    {
        if (_undo.Count == 0)
            return "Não há nenhuma ação sua para desfazer (sites, apps e scripts não se desfazem). Para o Ctrl+Z de um programa, use atalho.";
        var done = new List<string>();
        for (var i = 0; i < Math.Clamp(count, 1, MaxUndo) && _undo.Count > 0; i++)
        {
            var last = _undo[^1];
            _undo.RemoveAt(_undo.Count - 1);
            try { done.Add(last.Undo()); }
            catch (Exception ex) { done.Add($"Não deu para desfazer \"{last.What}\": {ex.Message}"); }
        }
        return string.Join("\n", done);
    }

    static readonly HashSet<string> OpenableFiles = [".pdf", ".png", ".jpg", ".jpeg", ".gif", ".webp", ".heic", ".mp4", ".mov", ".mkv", ".mp3", ".wav",
        ".m4a", ".doc", ".docx", ".odt", ".xls", ".xlsx", ".ods", ".ppt", ".pptx", ".odp"];

    /// <summary>Tests and tester agents look in a made-up folder instead of the person's.</summary>
    static IReadOnlyList<string> FindRoots => DryRun && MemoryOverride != null ? [Path.Combine(MemoryOverride, "Arquivos")] : FileFinder.DefaultRoots();

    static string FindFiles(string query, string kind, string when, string content = "")
    {
        if (query.Trim().Length == 0 && kind.Trim().Length == 0 && when.Trim().Length == 0 && content.Trim().Length == 0)
            return "Diga parte do nome, o que está escrito dentro, o tipo ou quando foi salvo.";
        if (kind.Trim().Length > 0 && FileFinder.KindExtensions(kind) == null) return $"Não conheço o tipo \"{kind}\".";
        if (FileFinder.Period(when, DateTime.Now) is not { } period) return $"Não entendi o período \"{when}\" (ex.: ontem, semana passada, últimos 10 dias).";
        var pt = CultureInfo.GetCultureInfo("pt-BR");
        string List(List<FileFinder.Hit> found) => string.Join("\n", found.Select((h, i) =>
            $"{i + 1}. {Path.GetFileName(h.Path)} — {h.Modified.ToString("dd/MM/yyyy HH:mm", pt)}, {Watchers.Size(h.Bytes)} — {h.Path}"));
        if (content.Trim().Length > 0)
        {
            // the index isn't asked in tests: their files are made up
            var inside = ContentSearch.Find(FindRoots, content, query, kind, period.From, period.To, useIndex: !DryRun);
            // what is written inside is what the person remembers: a guessed name, kind or period mustn't hide the file
            if (inside.Count == 0 && (query.Trim().Length > 0 || when.Trim().Length > 0 || kind.Trim().Length > 0))
                inside = ContentSearch.Find(FindRoots, content, null, null, null, null, useIndex: !DryRun);
            return inside.Count == 0
                ? $"Não achei nenhum arquivo com \"{content.Trim()}\" escrito dentro (olhei o índice do Windows e os textos e documentos Word)."
                : $"Achei {inside.Count} com \"{content.Trim()}\" dentro (o mais provável primeiro):\n" + List(inside);
        }
        var hits = FileFinder.Find(FindRoots, query, kind, period.From, period.To);
        var note = "";
        // people misremember when and what kind it was: the name matters most
        if (hits.Count == 0 && when.Trim().Length > 0 && query.Trim().Length > 0)
        {
            hits = FileFinder.Find(FindRoots, query, kind, null, null);
            if (hits.Count > 0) note = $"Nada de \"{when.Trim()}\"; fora desse período achei:\n";
        }
        if (hits.Count == 0 && kind.Trim().Length > 0 && query.Trim().Length > 0)
        {
            hits = FileFinder.Find(FindRoots, query, null, null, null);
            if (hits.Count > 0) note = $"Nenhum {kind.Trim()} com esse nome; de outros tipos achei:\n";
        }
        if (hits.Count == 0)
            return "Não achei nenhum arquivo assim nas pastas do usuário; tente outra palavra do nome.";
        return note + $"Achei {hits.Count} (o mais provável primeiro):\n" + List(hits);
    }

    static string OpenFile(string path)
    {
        var full = InsideHome(path);
        if (Directory.Exists(full))
        {
            if (!DryRun) Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { full }, UseShellExecute = false });
            return $"Abri a pasta {full}";
        }
        if (!File.Exists(full)) return $"Não existe o arquivo {full}. Veja os nomes com listar_pasta.";
        var extension = Path.GetExtension(full).ToLowerInvariant();
        if (DryRun && (TextFiles.Contains(extension) || OpenableFiles.Contains(extension))) return $"Abri {full}";
        if (TextFiles.Contains(extension))
            Process.Start(new ProcessStartInfo("notepad.exe") { ArgumentList = { full }, UseShellExecute = false });
        // never a program or a script: only documents, pictures and media
        else if (OpenableFiles.Contains(extension)) Process.Start(new ProcessStartInfo(full) { UseShellExecute = true });
        else return "Esse tipo de arquivo eu não abro (só textos, documentos, imagens e mídia).";
        return $"Abri {full}";
    }

    static string WrittenFolder => Path.Combine(DryRun && MemoryOverride != null ? MemoryOverride : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Jarvis");

    /// <summary>Tests and tester agents: the tools answer as usual but nothing opens on the PC, no key is pressed, and files
    /// go to <see cref="MemoryOverride"/> instead of Documents and the Desktop.</summary>
    internal static bool DryRun;
    /// <summary>Tester robots: the apps installed on their made-up PC (null: the real Start menu).</summary>
    internal static IReadOnlyList<string>? DryRunApps;

    /// <summary>Tester agents: (tool, arguments, result) for each tool Jarvis calls.</summary>
    internal Action<string, string, string>? ToolCalled;

    static List<FileInfo> WrittenTexts()
    {
        try
        {
            return Directory.Exists(WrittenFolder)
                ? new DirectoryInfo(WrittenFolder).EnumerateFiles("*.txt").OrderByDescending(f => f.LastWriteTimeUtc).Take(8).ToList()
                : [];
        }
        catch (IOException) { return []; }
        catch (UnauthorizedAccessException) { return []; }
    }

    static string Recycle(string path)
    {
        if (!File.Exists(path)) return $"{Path.GetFileName(path)} já não existe.";
        if (DryRun) File.Delete(path);
        else Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
            Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
        return $"Mandei {Path.GetFileName(path)} para a Lixeira (se ainda está aberto no Bloco de Notas, é só fechar).";
    }

    static string ReadNotes()
    {
        var notes = File.Exists(NotesFile) ? File.ReadAllText(NotesFile).Trim() : "";
        return notes.Length == 0 ? "Nenhuma anotação." : notes.Length > 4000 ? notes[^4000..] : notes;
    }

    string WriteInNotepad(string text, string title)
    {
        var folder = WrittenFolder;
        Directory.CreateDirectory(folder);
        var name = Regex.Replace(title, @"[<>:""/\\|?*\x00-\x1f]", "").Trim();
        if (name.Length == 0) name = $"Nota {DateTime.Now:yyyy-MM-dd HH'h'mm}";
        if (name.Length > 60) name = name[..60];
        var file = Path.Combine(folder, name + ".txt");
        var body = text.Replace("\r\n", "\n").Replace("\n", "\r\n");
        // the same title is a new version of a text Jarvis wrote: same file, and undo brings the old text back
        if (File.Exists(file))
        {
            var before = File.ReadAllText(file);
            File.WriteAllText(file, body, new UTF8Encoding(true));
            if (!DryRun) Process.Start(new ProcessStartInfo("notepad.exe") { ArgumentList = { file }, UseShellExecute = false });
            Did($"mudou o texto {file}", () =>
            {
                File.WriteAllText(file, before, new UTF8Encoding(true));
                if (!DryRun) Process.Start(new ProcessStartInfo("notepad.exe") { ArgumentList = { file }, UseShellExecute = false });
                return $"Voltei {Path.GetFileName(file)} para o texto anterior (reabri no Bloco de Notas).";
            });
            return $"Atualizei o texto no Bloco de Notas: {file}";
        }
        File.WriteAllText(file, body, new UTF8Encoding(true));
        if (!DryRun) Process.Start(new ProcessStartInfo("notepad.exe") { ArgumentList = { file }, UseShellExecute = false });
        Did($"escreveu {file}", () => Recycle(file));
        return $"Escrevi no Bloco de Notas: {file}";
    }

    string CreateFolder(string name)
    {
        var clean = Regex.Replace(name, @"[<>:""/\\|?*\x00-\x1f]", "").Trim();
        if (clean.Length == 0) clean = "Nova pasta";
        if (clean.Length > 80) clean = clean[..80];
        var path = Path.Combine(DryRun && MemoryOverride != null ? MemoryOverride : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), clean);
        if (Directory.Exists(path)) return $"A pasta já existia: {path}";
        Directory.CreateDirectory(path);
        Did($"criou a pasta {path}", () =>
        {
            if (!Directory.Exists(path)) return $"A pasta {clean} já não existe.";
            // something was put in it since: that stays
            if (Directory.EnumerateFileSystemEntries(path).Any()) return $"A pasta {clean} já tem arquivos; deixei como está.";
            Directory.Delete(path);
            return $"Apaguei a pasta {clean}.";
        });
        return $"Pasta criada: {path}";
    }

    string ChangePersonality(string wanted)
    {
        if (Personalities.Find(wanted) is not { } next) return $"Não conheço a personalidade \"{wanted}\" (padrao, serio, zoeiro, formal ou mae).";
        var settings = _host.Settings;
        var before = Personalities.For(settings.JarvisPersonality);
        settings.JarvisPersonality = next.Id;
        settings.Save();
        Jarvis.Personality = next;
        Did($"mudou a personalidade para {next.Name}", () =>
        {
            settings.JarvisPersonality = before.Id;
            settings.Save();
            Jarvis.Personality = before;
            return $"Voltei à personalidade {before.Name}.";
        });
        return $"Pronto: agora estou com a personalidade {next.Name} ({next.Description}). Responda já nessa personalidade, numa frase.";
    }

    string Sent(string path, string said)
    {
        _sent.Add(path);
        if (SentFiles.IsPicture(path)) _lastPicture = path;
        return said;
    }

    // the picture "circula o erro" means: the last print or image of this conversation
    string? _lastPicture;

    async Task<string> EditPicture(string action, string target, string caption, string path)
    {
        var source = path.Trim().Length > 0 ? InsideHome(path) : _lastPicture;
        if (source == null) return "Não tem imagem nesta conversa: tire um print (tirar_print) ou diga o caminho.";
        if (!File.Exists(source) || !SentFiles.IsPicture(source)) return $"Não achei a imagem {source}.";
        var (edited, message) = await PrintEditor.EditAsync(source, action, target, caption);
        if (edited == null) return message;
        Did($"editou a imagem ({action})", () => Recycle(edited));
        return Sent(edited, message + " A cópia editada está no Chat; não diga o caminho.");
    }

    /// <summary>A path the model gave, only if it stays inside the user's folder, also after junctions and links.</summary>
    static string InsideHome(string path)
    {
        var full = Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(Home, path));
        var home = Path.GetFullPath(Home).TrimEnd('\\') + "\\";
        if (!(full + "\\").StartsWith(home, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("Acesso permitido somente dentro da sua pasta de usuário.");
        if (IsPrivate(full[home.Length..]))
            throw new UnauthorizedAccessException("Essa pasta guarda senhas e chaves de programas: o Jarvis não mexe nela.");
        // a junction or symlink inside the profile could point anywhere: what counts is where it really leads
        if (File.Exists(full) || Directory.Exists(full))
        {
            var real = FinalPath(full);
            var realHome = (FinalPath(Home) ?? Home).TrimEnd('\\') + "\\";
            if (real == null || !(real.TrimEnd('\\') + "\\").StartsWith(realHome, StringComparison.OrdinalIgnoreCase))
                throw new UnauthorizedAccessException("Esse caminho leva para fora da sua pasta de usuário.");
            if (IsPrivate(real[Math.Min(real.Length, realHome.Length)..]))
                throw new UnauthorizedAccessException("Essa pasta guarda senhas e chaves de programas: o Jarvis não mexe nela.");
        }
        return full;
    }

    static readonly HashSet<string> SecretFolders = new([".ssh", ".aws", ".azure", ".gnupg", ".docker", ".kube", ".git", ".config"],
        StringComparer.OrdinalIgnoreCase);

    /// <summary>Where programs keep logins, keys and startup entries (inside the profile): AppData (Temp aside), the
    /// dot folders (.ssh, .aws, .config…) and files named like secrets.</summary>
    internal static bool IsPrivate(string relative)
    {
        var parts = relative.Replace('/', '\\').Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return false;
        if (parts[0].Equals("AppData", StringComparison.OrdinalIgnoreCase)
            && !(parts.Length >= 3 && parts[1].Equals("Local", StringComparison.OrdinalIgnoreCase) && parts[2].Equals("Temp", StringComparison.OrdinalIgnoreCase)))
            return true;
        if (parts.Any(p => p.StartsWith('.') && (p == parts[0] || SecretFolders.Contains(p)))) return true;
        return Regex.IsMatch(parts[^1], @"(token|secret|senha|password|credential|id_rsa|id_ed25519|\.env$|\.pem$|\.key$|\.pfx$|\.kdbx$|wallet)",
            RegexOptions.IgnoreCase);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition,
        uint flags, IntPtr template);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern uint GetFinalPathNameByHandleW(Microsoft.Win32.SafeHandles.SafeFileHandle file, StringBuilder path, uint size, uint flags);

    /// <summary>Where a file or folder really is, after every junction and link; null when it can't be opened.</summary>
    static string? FinalPath(string path)
    {
        // no access rights needed to ask; backup semantics opens folders too
        using var handle = CreateFileW(path, 0, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero);
        if (handle.IsInvalid) return null;
        var buffer = new StringBuilder(1024);
        var length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Capacity, 0);
        if (length == 0 || length >= buffer.Capacity) return null;
        var final = buffer.ToString();
        return final.StartsWith(@"\\?\UNC\", StringComparison.Ordinal) ? @"\\" + final[8..]
            : final.StartsWith(@"\\?\", StringComparison.Ordinal) ? final[4..] : final;
    }

    static string ListFolder(string path)
    {
        var folder = InsideHome(path.Length > 0 ? path : "Desktop");
        var items = new DirectoryInfo(folder).EnumerateFileSystemInfos().OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase).Take(60)
            .Select(i => (i is DirectoryInfo ? "[pasta] " : "") + i.Name);
        var list = string.Join("\n", items);
        return list.Length > 0 ? list : "(vazia)";
    }

    static readonly HashSet<string> TextFiles = [".txt", ".md", ".py", ".json", ".csv", ".log", ".lua", ".luau", ".js", ".html", ".css", ".ini", ".cs", ".xml"];

    /// <summary>The text of the page open in the browser (fetched again here, so a page behind a login shows its public part).</summary>
    async Task<string> ReadOpenPage()
    {
        if (DryRun) return "Página: https://exemplo.com/artigo\nComo economizar energia em casa. Desligue aparelhos da tomada, troque lâmpadas por LED e use a máquina de lavar cheia.";
        if (await _host.BrowserUrlAsync() is not { } url) return "Não achei um navegador aberto com uma página. Peça para o usuário abrir a página.";
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) DynamicIsland");
            request.Headers.AcceptLanguage.ParseAdd("pt-BR,pt;q=0.9,en;q=0.8");
            using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel.Token);
            if (!response.IsSuccessStatusCode) return $"A página {url} não abriu daqui ({(int)response.StatusCode}). Use ver_tela para ler o que está na tela.";
            if (response.Content.Headers.ContentType?.MediaType is { } type && !type.Contains("html") && !type.StartsWith("text/"))
                return $"A página {url} não é texto ({type}). Use ver_tela.";
            var buffer = new char[1_500_000];
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(cancel.Token));
            var read = await reader.ReadBlockAsync(buffer, cancel.Token);
            var text = BrowserTabs.PageText(new string(buffer, 0, read));
            if (text.Length < 80) return $"A página {url} veio quase vazia (deve precisar de login ou JavaScript). Use ver_tela.";
            return $"Página: {url}\n" + (text.Length > 6000 ? text[..6000] + "…" : text);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            return $"Não consegui abrir {url} daqui. Use ver_tela para ler o que está na tela.";
        }
    }

    static string ReadFile(string path)
    {
        var file = InsideHome(path);
        if (!TextFiles.Contains(Path.GetExtension(file).ToLowerInvariant())) return "Tipo de arquivo não suportado para leitura.";
        // only the start is read: a huge file never comes whole into memory
        using var reader = new StreamReader(file, detectEncodingFromByteOrderMarks: true);
        var buffer = new char[6000];
        var read = reader.ReadBlock(buffer, 0, buffer.Length);
        return new string(buffer, 0, read);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MemoryStatus
    {
        public uint Length, Load;
        public ulong Total, Free, PageTotal, PageFree, VirtualTotal, VirtualFree, ExtendedFree;
    }

    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    static string PcStatus()
    {
        var m = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        GlobalMemoryStatusEx(ref m);
        var disk = new DriveInfo("C");
        const double Gb = 1024.0 * 1024 * 1024;
        return $"RAM: {m.Load}% usada ({(m.Total - m.Free) / Gb:0.0} de {m.Total / Gb:0.0} GB). " +
               $"Disco C: {disk.AvailableFreeSpace / Gb:0.0} GB livres de {disk.TotalSize / Gb:0} GB.";
    }

    /// <summary>Set by the island: applies volume to Spotify only (null = no Spotify session).</summary>
    public static Func<string, double, string?>? SpotifyVolume;

    /// <summary>The Windows Magnifier: opens at 200%, then Win + / Win - change the zoom; closing it ends the zoom.</summary>
    static string Magnifier(string action)
    {
        var running = Process.GetProcessesByName("Magnify");
        try
        {
            if (DryRun) return action == "desligar" ? "Lupa desligada." : $"Lupa: {action}.";
            switch (action)
            {
                case "desligar":
                    foreach (var p in running) p.Kill();
                    return running.Length > 0 ? "Lupa desligada: a tela voltou ao normal." : "A Lupa já estava desligada.";
                case "diminuir":
                    if (running.Length == 0) return "A Lupa está desligada; a tela já está no tamanho normal.";
                    RemoteInput.Combo(0x5B, 0xBD); // Win + -
                    return "Diminuí o zoom da Lupa.";
                default:
                    if (running.Length == 0)
                    {
                        Process.Start(new ProcessStartInfo("magnify.exe") { UseShellExecute = true });
                        return "Liguei a Lupa: a tela ficou 2 vezes maior. Para sair, peça para desligar a lupa (ou Windows + Esc).";
                    }
                    RemoteInput.Combo(0x5B, 0xBB); // Win + +
                    return "Aumentei mais o zoom da Lupa.";
            }
        }
        finally { foreach (var p in running) p.Dispose(); }
    }

    static string Volume(string action, double percent)
    {
        if (DryRun) return $"Volume: {action}{(action == "definir" ? $" {percent:0}%" : "")}.";
        if (SpotifyVolume?.Invoke(action, percent) is { } spotify) return spotify;
        if (action == "tirar_mudo") action = "mudo";
        byte key = action switch { "aumentar" => 0xAF, "diminuir" => 0xAE, "mudo" => 0xAD, _ => 0 };
        if (key == 0) return "Sem Spotify tocando, só consigo aumentar, diminuir ou pôr no mudo o volume do Windows.";
        for (var i = 0; i < (action == "mudo" ? 1 : 5); i++) Native.PressKey(key);
        return $"Volume: {action}.";
    }

    static async Task<string> Download(string url, TimeSpan? timeout = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("Mozilla/5.0 DynamicIsland-Jarvis");
        using var limit = new CancellationTokenSource(timeout ?? TimeSpan.FromSeconds(40));
        using var response = await Http.SendAsync(request, limit.Token);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(limit.Token);
    }

    static async Task<string> SearchWikipedia(string query)
    {
        var lines = new List<string>();
        foreach (var language in new[] { "pt", "en" })
        {
            var json = JsonNode.Parse(await Download($"https://{language}.wikipedia.org/w/api.php?action=query&list=search&format=json&srlimit=3&srsearch=" +
                                                     Uri.EscapeDataString(query)));
            foreach (var item in json?["query"]?["search"]?.AsArray() ?? [])
                lines.Add($"- {item?["title"]}: {WebUtility.HtmlDecode(Regex.Replace(item?["snippet"]?.ToString() ?? "", "<[^>]+>", "")).Trim()}");
            if (lines.Count > 0) break;
        }
        return lines.Count > 0 ? string.Join("\n", lines) : "Sem resultados. Sugira abrir uma pesquisa no navegador com abrir_site.";
    }

    static async Task<string> Weather(string city)
    {
        try { return await WttrWeather(city); }
        // wttr.in is often slow: Open-Meteo answers for a named city
        catch (Exception ex) when (city.Trim().Length > 0 && ex is HttpRequestException or TaskCanceledException or OperationCanceledException or JsonException or NullReferenceException)
        {
            Log.Warn("Jarvis clima", "wttr.in: " + ex.Message);
            return await OpenMeteoWeather(city);
        }
    }

    static async Task<string> WttrWeather(string city)
    {
        var json = JsonNode.Parse(await Download("https://wttr.in/" + Uri.EscapeDataString(city) + "?format=j1&lang=pt", TimeSpan.FromSeconds(12)))!;
        var now = json["current_condition"]![0]!;
        var description = (now["lang_pt"] ?? now["weatherDesc"])?[0]?["value"]?.ToString();
        var today = json["weather"]![0]!;
        var area = json["nearest_area"]?[0]?["areaName"]?[0]?["value"]?.ToString();
        return (string.IsNullOrWhiteSpace(city) && area != null ? $"Em {area} (pela localização da internet): " : "") +
               $"{description}, {now["temp_C"]}°C (sensação {now["FeelsLikeC"]}°C), umidade {now["humidity"]}%. " +
               $"Hoje: mín {today["mintempC"]}°C, máx {today["maxtempC"]}°C.";
    }

    static async Task<string> OpenMeteoWeather(string city)
    {
        var places = JsonNode.Parse(await Download("https://geocoding-api.open-meteo.com/v1/search?count=1&language=pt&name=" + Uri.EscapeDataString(city.Trim()),
            TimeSpan.FromSeconds(12)));
        if (places?["results"]?[0] is not JsonObject place) return $"Não achei a cidade \"{city}\".";
        var lat = place["latitude"]!.GetValue<double>().ToString(CultureInfo.InvariantCulture);
        var lon = place["longitude"]!.GetValue<double>().ToString(CultureInfo.InvariantCulture);
        var json = JsonNode.Parse(await Download($"https://api.open-meteo.com/v1/forecast?latitude={lat}&longitude={lon}&timezone=auto&forecast_days=1" +
            "&current=temperature_2m,apparent_temperature,relative_humidity_2m,weather_code" +
            "&daily=temperature_2m_min,temperature_2m_max,precipitation_probability_max", TimeSpan.FromSeconds(12)))!;
        var now = json["current"]!;
        var day = json["daily"]!;
        static int Round(JsonNode? n) => (int)Math.Round(n?.GetValue<double>() ?? 0);
        return $"Em {place["name"]}: {WeatherCode(Round(now["weather_code"]))}, {Round(now["temperature_2m"])}°C " +
               $"(sensação {Round(now["apparent_temperature"])}°C), umidade {Round(now["relative_humidity_2m"])}%. " +
               $"Hoje: mín {Round(day["temperature_2m_min"]?[0])}°C, máx {Round(day["temperature_2m_max"]?[0])}°C, " +
               $"chance de chuva {Round(day["precipitation_probability_max"]?[0])}%.";
    }

    /// <summary>Open-Meteo's WMO weather codes in words.</summary>
    internal static string WeatherCode(int code) => code switch
    {
        0 => "céu limpo",
        1 or 2 => "parcialmente nublado",
        3 => "nublado",
        45 or 48 => "neblina",
        51 or 53 or 55 or 56 or 57 => "garoa",
        61 or 63 or 66 or 80 or 81 => "chuva",
        65 or 67 or 82 => "chuva forte",
        71 or 73 or 75 or 77 or 85 or 86 => "neve",
        95 or 96 or 99 => "tempestade",
        _ => "tempo variável",
    };

    static async Task<string> Quote(string codes)
    {
        var pairs = Regex.Matches(codes.ToUpperInvariant(), "[A-Z]{3}").Select(m => m.Value + "-BRL").Distinct().Take(5).ToList();
        if (pairs.Count == 0) pairs.Add("USD-BRL");
        var json = JsonNode.Parse(await Download("https://economia.awesomeapi.com.br/json/last/" + string.Join(",", pairs)))!.AsObject();
        var pt = CultureInfo.GetCultureInfo("pt-BR");
        return string.Join(" ", json.Select(p =>
        {
            var q = p.Value!;
            var bid = double.Parse(q["bid"]!.ToString(), CultureInfo.InvariantCulture);
            var change = double.Parse(q["pctChange"]!.ToString(), CultureInfo.InvariantCulture);
            return $"{q["name"]}: R$ {bid.ToString(bid < 10 ? "N2" : "N0", pt)} ({(change >= 0 ? "+" : "")}{change.ToString("0.##", pt)}% no dia, {q["create_date"]}).";
        }));
    }

    string Reminder(double minutes, string text)
    {
        // the island already says "Lembrete:"
        text = Regex.Replace(text, @"^\s*lembrete\s*[:\-]\s*", "", RegexOptions.IgnoreCase);
        minutes = Math.Clamp(minutes, 0.1, 24 * 60);
        OnHost(() => _host.Remind(minutes, text), "");
        return $"Lembrete agendado para daqui a {minutes.ToString("0.#", CultureInfo.GetCultureInfo("pt-BR"))} minuto(s).";
    }

    string Schedule(string hour, string days, string kind, string text)
    {
        var settings = _host.Settings;
        text = Regex.Replace(text, @"\s+", " ").Trim();
        if (text.Length == 0) return "Faltou dizer o que fazer.";
        if (!Schedules.TryTime(hour, out var time)) return $"Não entendi o horário \"{hour}\" (use HH:mm).";
        if (Schedules.NormalizeDays(days, DateTime.Today) is not { } when) return $"Não entendi os dias \"{days}\".";
        if (settings.Schedules.Count >= Schedules.MaxSchedules) return "Já tem agendamentos demais; cancele algum antes.";
        var schedule = new JarvisSchedule
        {
            Time = time.ToString(@"hh\:mm"), Days = when, Kind = kind == "pedir" ? "pedir" : "lembrar", Text = text.Length > 300 ? text[..300] : text,
        };
        // set for today but the time already passed: it would never run
        if (when == DateTime.Today.ToString("yyyy-MM-dd") && DateTime.Now.TimeOfDay > time) return "Esse horário de hoje já passou.";
        if (settings.Schedules.Any(s => s.Time == schedule.Time && s.Days == schedule.Days && s.Kind == schedule.Kind &&
                string.Equals(s.Text, schedule.Text, StringComparison.OrdinalIgnoreCase)))
            return $"Isso já estava agendado ({Schedules.Describe(schedule)}); não criei outro.";
        // something that will act on its own later is never saved without the person seeing it (a page or file Jarvis read could ask for it)
        if (schedule.Kind == "pedir" && !_host.Confirm("O Jarvis quer agendar uma ação",
                $"{Schedules.Describe(schedule)}\n\nNesse horário ele vai fazer isso sozinho. Permitir?"))
            return "O usuário NÃO permitiu o agendamento. Nada foi agendado.";
        settings.Schedules.Add(schedule);
        settings.Save();
        Did($"agendou {Schedules.Describe(schedule)}", () =>
        {
            settings.Schedules.RemoveAll(s => s.Id == schedule.Id);
            settings.Save();
            return "Cancelei o agendamento.";
        });
        return "Agendado: " + Schedules.Describe(schedule) + "." +
               (schedule.Kind == "lembrar" ? " Na hora aparece na ilha, é falado em voz alta e chega como notificação no celular pareado." : "");
    }

    string CancelSchedule(string part)
    {
        var settings = _host.Settings;
        part = part.Trim();
        var gone = settings.Schedules.RemoveAll(s => part.Length > 0 && Schedules.Describe(s).Contains(part, StringComparison.OrdinalIgnoreCase));
        settings.Save();
        return gone == 0 ? "Nenhum agendamento com isso." : $"Cancelei {gone} agendamento(s).";
    }

    string SaveRoutine(string name, string steps)
    {
        var settings = _host.Settings;
        name = Regex.Replace(name, @"\s+", " ").Trim();
        steps = Regex.Replace(steps, @"\s+", " ").Trim();
        if (name.Length == 0 || steps.Length == 0) return "Faltou o nome ou os passos.";
        if (!_host.Confirm("O Jarvis quer criar uma rotina", $"Quando você disser \"{name}\", ele vai: {steps}\n\nPermitir?"))
            return "O usuário NÃO permitiu a rotina. Nada foi guardado.";
        settings.Routines.RemoveAll(r => r.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (settings.Routines.Count >= Schedules.MaxRoutines) return "Já tem rotinas demais; apague alguma antes.";
        settings.Routines.Add(new JarvisRoutine { Name = name.Length > 40 ? name[..40] : name, Steps = steps.Length > 400 ? steps[..400] : steps });
        settings.Save();
        return $"Rotina \"{name}\" guardada: é só dizer \"{name}\".";
    }

    string DeleteRoutine(string name)
    {
        var settings = _host.Settings;
        var gone = settings.Routines.RemoveAll(r => r.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));
        settings.Save();
        return gone == 0 ? $"Não tem rotina \"{name}\"." : $"Apaguei a rotina \"{name}\".";
    }

    string Remember(string fact)
    {
        fact = Regex.Replace(fact, @"\s+", " ").Trim();
        if (fact.Length > 300) fact = fact[..300];
        if (fact.Length > 0 && !_facts.Contains(fact))
        {
            _facts.Add(fact);
            if (_facts.Count > MaxFacts) _facts.RemoveRange(0, _facts.Count - MaxFacts);
            SaveMemory();
            Did($"guardou na memória \"{Short(fact)}\"", () =>
            {
                _facts.Remove(fact);
                SaveMemory();
                return $"Esqueci \"{Short(fact)}\".";
            });
        }
        return $"Guardado para sempre: {fact}";
    }

    string Forget(string part)
    {
        part = part.Trim();
        var before = _facts.Count;
        _facts.RemoveAll(f => f.Contains(part, StringComparison.OrdinalIgnoreCase));
        SaveMemory();
        return $"Apaguei {before - _facts.Count} lembrança(s).";
    }

    async Task<string> RunScriptAsync(string code, string description)
    {
        if (code.Trim().Length == 0) return "Script vazio.";
        var allowed = System.Windows.Application.Current?.Dispatcher is { } ui
            ? await ui.InvokeAsync(() => _host.ConfirmScriptAsync(description, code)).Task.Unwrap()
            : await _host.ConfirmScriptAsync(description, code);
        if (!allowed)
            return "O usuário clicou em Não (ou fechou) a janela de permissão. Nada foi executado. Se ele disser que autoriza, " +
                   "chame executar_script de novo: a janela aparece outra vez e ele clica em Permitir.";
        if (DryRun) return "Código de saída: 0\n(teste) O usuário permitiu; na simulação o script não roda de verdade e não tem saída.";
        var start = new ProcessStartInfo("powershell.exe")
        {
            WorkingDirectory = Home, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command",
                     "[Console]::OutputEncoding=[Text.Encoding]::UTF8; " + code })
            start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try { await process.WaitForExitAsync(limit.Token); }
        catch (OperationCanceledException)
        {
            try { process.Kill(true); } catch { }
            return "O script passou de 90 s e foi interrompido.";
        }
        var o = (await output).Trim();
        var e = (await error).Trim();
        return $"Código de saída: {process.ExitCode}\n" + (o.Length > 0 ? $"Saída:\n{(o.Length > 3000 ? o[^3000..] : o)}\n" : "Sem saída.\n") +
               (e.Length > 0 ? $"Erros:\n{(e.Length > 1500 ? e[^1500..] : e)}" : "");
    }
}
