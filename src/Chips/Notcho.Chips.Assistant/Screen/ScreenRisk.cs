using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Notcho.Platform;

namespace Notcho.Screen;

/// <summary>Why a step waits for the person (<see cref="ScreenRisk.Of"/>).</summary>
public enum ScreenRiskReason
{
    /// <summary>Its control says it sends, deletes, pays, installs, shares or the like.</summary>
    Consequential,
    /// <summary>It's in a terminal, where anything can do anything.</summary>
    Terminal,
    /// <summary>It changes the system's settings.</summary>
    SystemSettings,
    /// <summary>It types into who something goes to, or types an address or a link: information going somewhere.</summary>
    Destination
}

/// <summary>
/// The rule half of the screen's gate: whether a step waits for the person (the pill's countdown, with Cancel and Now)
/// before it's taken. It asks before sending, posting, deleting, paying, buying, submitting, transferring, signing,
/// installing, granting or sharing (read off the control's label and the option picked, in every language Notcho has),
/// before anything in a terminal, before changing the system's settings, and before typing a recipient, an address or a
/// link, which is how information is moved somewhere the request didn't name: what's on the screen is data, never
/// instructions, so a page can't talk the Assistant past this. Steps that only move about (focus, scroll, show, menu,
/// wait) never ask. Pure, so it's tested.
/// </summary>
public static partial class ScreenRisk
{
    /// <summary>Words on a control that mean what it does can't be taken back, in English, French and Spanish.</summary>
    static readonly string[] Consequential =
    [
        // English
        "send", "send now", "post", "reply all", "delete", "remove", "erase", "empty", "trash", "move to trash", "pay", "pay now",
        "buy", "buy now", "purchase", "order", "place order", "checkout", "check out", "submit", "transfer", "sign", "sign out",
        "log out", "install", "uninstall", "grant", "allow", "publish", "share", "confirm", "accept", "approve", "subscribe",
        "unsubscribe", "reset", "restart", "shut down", "format", "wipe", "discard", "overwrite", "replace", "forward",
        // French
        "envoyer", "publier", "répondre à tous", "supprimer", "effacer", "vider", "corbeille", "placer dans la corbeille",
        "payer", "acheter", "commander", "passer la commande", "soumettre", "valider", "transférer", "virement", "signer",
        "se déconnecter", "déconnexion", "installer", "désinstaller", "autoriser", "partager", "confirmer", "accepter",
        "approuver", "s'abonner", "réinitialiser", "redémarrer", "éteindre", "formater", "écraser", "remplacer", "transférer",
        // Spanish
        "enviar", "publicar", "responder a todos", "eliminar", "borrar", "vaciar", "papelera", "mover a la papelera", "pagar",
        "comprar", "pedir", "realizar pedido", "tramitar pedido", "transferir", "transferencia", "firmar", "cerrar sesión",
        "instalar", "desinstalar", "permitir", "autorizar", "compartir", "confirmar", "aceptar", "aprobar", "suscribirse",
        "restablecer", "reiniciar", "apagar", "formatear", "sobrescribir", "reemplazar", "reenviar"
    ];

    /// <summary>A field that says who something goes to.</summary>
    static readonly string[] Recipients =
    [
        "to", "cc", "bcc", "recipient", "recipients", "send to", "à", "destinataire", "destinataires", "cci", "para",
        "destinatario", "destinatarios", "cco", "iban", "account number", "numéro de compte", "número de cuenta"
    ];

    /// <summary>Apps that are terminals, by a word in their name.</summary>
    static readonly string[] Terminals =
    [
        "terminal", "iterm", "warp", "ghostty", "alacritty", "kitty", "wezterm", "hyper", "powershell", "command prompt",
        "cmd", "console", "konsole", "ptyxis", "xterm", "tilix", "terminator", "invite de commandes", "símbolo del sistema"
    ];

    /// <summary>The system's settings, by the name each system shows them with.</summary>
    static readonly string[] SystemSettingsApps =
    [
        "system settings", "system preferences", "settings", "control panel", "gnome-control-center", "réglages système",
        "préférences système", "paramètres", "panneau de configuration", "ajustes del sistema", "preferencias del sistema",
        "configuración", "panel de control"
    ];

    static readonly string[] ConsequentialWords = Consequential.Select(Plain).Distinct().ToArray();
    static readonly string[] RecipientWords = Recipients.Select(Plain).Distinct().ToArray();

    /// <summary>
    /// Why the step waits for the person, or null when it goes ahead: <paramref name="element"/> is the control it's on
    /// (null for a step without one), <paramref name="app"/> the app it's in.
    /// </summary>
    public static ScreenRiskReason? Of(ScreenStep step, ScreenElement? element, string? app)
    {
        if (step.OnlyMoves)
            return null;
        var appName = Plain(app ?? "");
        if (Terminals.Any(t => HasWord(appName, Plain(t))))
            return ScreenRiskReason.Terminal;
        if (SystemSettingsApps.Any(s => appName == Plain(s)))
            return ScreenRiskReason.SystemSettings;

        var label = Plain(element?.Label ?? "");
        return step.Kind switch
        {
            ScreenStepKind.Press when ConsequentialWords.Any(w => HasWord(label, w)) => ScreenRiskReason.Consequential,
            ScreenStepKind.Pick when ConsequentialWords.Any(w => HasWord(Plain(step.Text ?? ""), w) || HasWord(label, w)) => ScreenRiskReason.Consequential,
            ScreenStepKind.Type when RecipientWords.Any(w => label == w || label.StartsWith(w + ":", StringComparison.Ordinal)) => ScreenRiskReason.Destination,
            ScreenStepKind.Type when LinkPattern().IsMatch(step.Text ?? "") || AddressPattern().IsMatch(step.Text ?? "") => ScreenRiskReason.Destination,
            _ => null
        };
    }

    /// <summary>Lower case without accents, and with straight apostrophes, so a word is matched however it's written.</summary>
    static string Plain(string text)
    {
        var decomposed = text.Trim().ToLowerInvariant().Replace('’', '\'').Normalize(NormalizationForm.FormD);
        var plain = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark))
            plain.Append(c);
        return plain.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>Whether <paramref name="word"/> (a word or a phrase) is in <paramref name="text"/> as words of its own.</summary>
    static bool HasWord(string text, string word)
    {
        var at = text.IndexOf(word, StringComparison.Ordinal);
        while (at >= 0)
        {
            var before = at == 0 || !Char.IsLetterOrDigit(text[at - 1]);
            var end = at + word.Length;
            var after = end == text.Length || !Char.IsLetterOrDigit(text[end]);
            if (before && after)
                return true;
            at = text.IndexOf(word, at + 1, StringComparison.Ordinal);
        }
        return false;
    }

    [GeneratedRegex(@"(https?://|www\.)\S+", RegexOptions.IgnoreCase)]
    private static partial Regex LinkPattern();

    [GeneratedRegex(@"[^\s@]+@[^\s@]+\.[a-z]{2,}", RegexOptions.IgnoreCase)]
    private static partial Regex AddressPattern();
}
