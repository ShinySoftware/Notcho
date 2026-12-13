using Shiny;
using Notcho.Chips;

namespace Notcho.Services.Deck;

/// <summary>
/// What each paired phone is allowed (<see cref="IWebGrant"/>), kept in <see cref="DeckSettings.DeckPhoneGrants"/>: only
/// what was set for a phone is stored, so a grant a phone was never asked about follows
/// <see cref="IWebGrant.AllowedAtFirst"/>, for phones paired before the grant existed too. The Deck's server asks it before a
/// phone reaches a page that needs a grant.
/// </summary>
[Singleton(AsSelf = true)]
public sealed class PhoneGrants
{
    readonly DeckSettings settings;
    readonly IReadOnlyList<IWebGrant> all;
    volatile IReadOnlyDictionary<(string Phone, string Grant), bool> set;

    public PhoneGrants(DeckSettings settings, IEnumerable<IWebGrant> grants)
    {
        this.settings = settings;
        this.all = grants.DistinctBy(g => g.Id).ToList();
        this.set = Read(settings.DeckPhoneGrants);
        settings.Changed += (_, key) =>
        {
            if (key != nameof(DeckSettings.DeckPhoneGrants))
                return;
            this.set = Read(settings.DeckPhoneGrants);
            this.Changed?.Invoke(this, EventArgs.Empty);
        };
    }

    /// <summary>A phone's grants changed. On the thread that changed them.</summary>
    public event EventHandler? Changed;

    /// <summary>The grants this computer can give, as the chips registered them.</summary>
    public IReadOnlyList<IWebGrant> Grants => this.all.Where(g => g.IsAvailable).ToList();

    public bool IsAllowed(string phoneId, string grantId)
        => this.set.TryGetValue((phoneId, grantId), out var allowed) ? allowed : this.all.FirstOrDefault(g => g.Id == grantId)?.AllowedAtFirst == true;

    public void Allow(string phoneId, string grantId, bool allow)
        => this.Write(this.set.Where(p => p.Key != (phoneId, grantId)).Append(new((phoneId, grantId), allow)));

    /// <summary>A phone removed: nothing it was given is kept, so pairing again starts afresh.</summary>
    public void Forget(string phoneId) => this.Write(this.set.Where(p => p.Key.Phone != phoneId));

    public void ForgetAll() => this.Write([]);

    void Write(IEnumerable<KeyValuePair<(string Phone, string Grant), bool>> grants)
        => this.settings.DeckPhoneGrants = [.. grants.Select(p => Format(p.Key.Phone, p.Key.Grant, p.Value))];

    internal static string Format(string phoneId, string grantId, bool allowed) => $"{phoneId}|{grantId}|{(allowed ? "1" : "0")}";

    /// <summary>The stored lines, a line that can't be read left out; the last of two for one phone and grant wins.</summary>
    internal static IReadOnlyDictionary<(string Phone, string Grant), bool> Read(IEnumerable<string> lines)
    {
        var grants = new Dictionary<(string, string), bool>();
        foreach (var parts in lines.Select(l => l.Split('|')).Where(p => p.Length == 3 && p[0].Length > 0 && p[1].Length > 0))
            grants[(parts[0], parts[1])] = parts[2] == "1";
        return grants;
    }
}

/// <summary>A paired phone driving this computer's mouse and keyboard from the Remote page (and the Jog page). Off for a new phone.</summary>
sealed class InputGrant(IEnumerable<Notcho.Platform.IRemoteInput> input, InputGrantLocalized l) : IWebGrant
{
    /// <summary>Stored with each phone's grants: never renamed.</summary>
    public const string GrantId = "input";

    public string Id => GrantId;
    public string Name => l.Name;
    public string Description => l.Description;
    public string Symbol => "keyboard";
    public bool AllowedAtFirst => false;
    public bool IsAvailable => input.FirstOrDefault()?.IsAvailable == true;
}
