using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Notcho.Deck;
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
        "terminal", "iterm", "iterm2", "warp", "ghostty", "alacritty", "kitty", "wezterm", "hyper", "powershell", "command prompt",
        "cmd", "console", "konsole", "ptyxis", "xterm", "tilix", "terminator", "invite de commandes", "símbolo del sistema"
    ];

    /// <summary>The system's settings, by the name each system shows them with.</summary>
    static readonly string[] SystemSettingsApps =
    [
        "system settings", "system preferences", "settings", "control panel", "gnome-control-center", "réglages système",
        "préférences système", "paramètres", "panneau de configuration", "ajustes del sistema", "preferencias del sistema",
        "configuración", "panel de control"
    ];

    /// <summary>
    /// Words on a button that mean Return may send what's being written: with one in the window (or a recipient's field),
    /// Return waits for the person as the button's press would.
    /// </summary>
    static readonly string[] Sends =
    [
        "send", "post", "reply", "submit", "publish", "pay", "buy", "tweet", "comment",
        "envoyer", "publier", "répondre", "soumettre", "payer", "acheter", "commenter",
        "enviar", "publicar", "responder", "pagar", "comprar", "comentar"
    ];

    /// <summary>
    /// Shortcuts that send, delete, quit, close without saving, empty or force something, as a Mac, Windows and Linux
    /// have them: modifiers in <see cref="InputModifiers.All"/>' order, then the key's code.
    /// </summary>
    static readonly HashSet<string> RiskyCombos =
    [
        "meta+Enter", "ctrl+Enter", "meta+NumpadEnter", "ctrl+NumpadEnter", "alt+Enter",
        "meta+Backspace", "meta+Delete", "alt+meta+Backspace", "shift+meta+Backspace", "shift+alt+meta+Backspace", "shift+Delete",
        "meta+KeyQ", "ctrl+KeyQ", "shift+meta+KeyQ", "ctrl+meta+KeyQ", "alt+F4", "ctrl+F4",
        "meta+KeyW", "ctrl+KeyW", "shift+meta+KeyW", "shift+ctrl+KeyW",
        "ctrl+alt+Delete", "alt+meta+Escape", "shift+ctrl+Escape", "meta+KeyD"
    ];

    /// <summary>File managers, where Delete alone sends what's selected to the Trash or the Recycle Bin.</summary>
    static readonly string[] FileManagers =
    [
        "finder", "file explorer", "explorer", "files", "nautilus", "dolphin", "thunar", "nemo", "explorateur de fichiers",
        "fichiers", "explorador de archivos", "archivos"
    ];

    static readonly string[] ConsequentialWords = Consequential.Select(Plain).Distinct().ToArray();
    static readonly string[] RecipientWords = Recipients.Select(Plain).Distinct().ToArray();
    static readonly string[] SendWords = Sends.Select(Plain).Distinct().ToArray();

    /// <summary>
    /// Why the step waits for the person, or null when it goes ahead: <paramref name="element"/> is the control it's on
    /// (for a click at a place, the control the look has there; for typing through the keyboard, the control that has
    /// the focus; null for a step without one), <paramref name="app"/> the app it's in, and <paramref name="look"/> the
    /// latest look's controls, which say whether Return would send.
    /// </summary>
    /// <remarks>
    /// A step at a place is judged by the words the model gave for what's there and by the control the look has there,
    /// whichever is riskier, so a place can't be made to look harmless by what it's called.
    /// </remarks>
    public static ScreenRiskReason? Of(ScreenStep step, ScreenElement? element, string? app, IReadOnlyList<ScreenElement>? look = null)
    {
        if (step.OnlyMoves)
            return null;
        var appName = Plain(app ?? "");
        if (Terminals.Any(t => HasWord(appName, Plain(t))))
            return ScreenRiskReason.Terminal;
        if (SystemSettingsApps.Any(s => appName == Plain(s)))
            return ScreenRiskReason.SystemSettings;

        var label = Plain(element?.Label ?? "");
        var says = Plain(step.Says ?? "");
        var written = step.Text ?? "";
        return step.Kind switch
        {
            ScreenStepKind.Click or ScreenStepKind.DoubleClick or ScreenStepKind.RightClick or ScreenStepKind.MiddleClick or ScreenStepKind.Drag
                when ConsequentialWords.Any(w => HasWord(label, w) || HasWord(says, w)) => ScreenRiskReason.Consequential,
            ScreenStepKind.Key when step.Combo is { } combo && KeyRisk(combo, appName, look) => ScreenRiskReason.Consequential,
            ScreenStepKind.Write when IsRecipient(label) => ScreenRiskReason.Destination,
            ScreenStepKind.Write when LinkPattern().IsMatch(written) || AddressPattern().IsMatch(written) => ScreenRiskReason.Destination,
            ScreenStepKind.Write when written.Contains('\n') && WouldSend(look) => ScreenRiskReason.Consequential,
            ScreenStepKind.Press when ConsequentialWords.Any(w => HasWord(label, w)) => ScreenRiskReason.Consequential,
            ScreenStepKind.Pick when ConsequentialWords.Any(w => HasWord(Plain(step.Text ?? ""), w) || HasWord(label, w)) => ScreenRiskReason.Consequential,
            ScreenStepKind.Type when IsRecipient(label) => ScreenRiskReason.Destination,
            ScreenStepKind.Type when LinkPattern().IsMatch(step.Text ?? "") || AddressPattern().IsMatch(step.Text ?? "") => ScreenRiskReason.Destination,
            _ => null
        };
    }

    static bool IsRecipient(string label) => RecipientWords.Any(w => label == w || label.StartsWith(w + ":", StringComparison.Ordinal));

    /// <summary>
    /// A key that waits: a shortcut that sends, deletes, quits, closes or forces; Return where the window has something
    /// that sends or a recipient's field; Delete alone in a file manager.
    /// </summary>
    static bool KeyRisk(KeyCombo combo, string app, IReadOnlyList<ScreenElement>? look)
    {
        var written = String.Join("+", combo.Modifiers.Append(combo.Code));
        if (RiskyCombos.Contains(written))
            return true;
        var plain = combo.Modifiers.All(m => m == InputModifiers.Shift);
        if (plain && combo.Code is "Enter" or "NumpadEnter")
            return WouldSend(look);
        return combo.Modifiers.Count == 0 && combo.Code is "Delete" or "Backspace" && FileManagers.Any(f => app == Plain(f));
    }

    /// <summary>The window has a button that sends, or a field for who something goes to: Return there may send.</summary>
    static bool WouldSend(IReadOnlyList<ScreenElement>? look) => look != null && look.Any(e =>
    {
        var label = Plain(e.Label ?? "");
        return e.Role.Contains("button", StringComparison.OrdinalIgnoreCase) && SendWords.Any(w => HasWord(label, w))
            || e.Role.Contains("field", StringComparison.OrdinalIgnoreCase) && IsRecipient(label);
    });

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
