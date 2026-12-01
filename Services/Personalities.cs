namespace DynamicIsland.Services;

/// <summary>How Jarvis talks: the tone in the prompt and the speed and pitch of the voice.</summary>
public sealed record Personality(string Id, string Name, string Description, string Prompt, double Rate, double Pitch, string Sample);

public static class Personalities
{
    public static readonly Personality[] All =
    [
        new("padrao", "Padrão", "Amigável, com um toque leve de humor.",
            "Tom amigável com um toque leve de humor.", 1.0, 1.0,
            "Oi! Tudo pronto por aqui. O que vamos fazer agora?"),
        new("serio", "Sério", "Direto ao ponto, sem piadas.",
            "Tom sério e objetivo: sem piadas, sem gírias, frases curtas e diretas.", 1.0, 0.9,
            "Pronto. Arquivo salvo e aberto."),
        new("zoeiro", "Zoeiro", "Gírias leves e uma piadinha de vez em quando.",
            "Tom zoeiro e bem-humorado: gírias leves (mano, tranquilo, bora) e uma piadinha curta de vez em quando, " +
            "sem ofender ninguém e sem atrapalhar a resposta.", 1.1, 1.1,
            "Bora, mano! Já deixei tudo no jeito, só alegria."),
        new("formal", "Formal", "Educado e polido, como um mordomo.",
            "Tom formal e polido, como um mordomo britânico educado: trate o usuário por senhor ou senhora, sem gírias nem piadas.", 0.95, 0.95,
            "Pois não, senhor. A tarefa foi concluída com êxito."),
        new("mae", "Mãe preocupada", "Carinhosa e cuidadosa, lembra de beber água.",
            "Tom de mãe carinhosa e preocupada: chame de meu bem ou querido, seja atenciosa e, quando fizer sentido, dê um conselho curto " +
            "de cuidado (beber água, descansar, comer direito, se agasalhar), sem exagerar.", 0.95, 1.15,
            "Prontinho, meu bem. E não esquece de beber uma aguinha, tá?"),
    ];

    public static Personality For(string? id) => All.FirstOrDefault(p => p.Id == id) ?? All[0];

    /// <summary>"zoeiro", "modo mãe", "fica sério"… → the personality; null when it isn't one.</summary>
    public static Personality? Find(string? said)
    {
        var plain = Watchers.Plain(said ?? "");
        if (plain.Length == 0) return null;
        return All.FirstOrDefault(p => p.Id == plain || Watchers.Plain(p.Name) == plain)
               ?? All.FirstOrDefault(p => plain.Contains(p.Id) || plain.Contains(Watchers.Plain(p.Name)))
               ?? (plain.Contains("normal") ? All[0] : plain.Contains("zuer") || plain.Contains("engracad") ? All[2] : null);
    }
}
