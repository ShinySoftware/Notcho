namespace Notcho.Chips;

/// <summary>
/// Share's set of files, for other chips: the tray hands it the files picked there, and they're shared over the network
/// (a link and a QR code, this network's or a public one) in place of the shared folder. Registered with the Share chip;
/// without it, a chip that offers to share this way leaves the offer out.
/// </summary>
public interface IFileShare
{
    /// <summary>The tab that shows what's shared, with its link and code to hand out ("Share").</summary>
    string Tab { get; }

    /// <summary>
    /// Shares these files from where they are, nothing copied: they become the set shared, in place of what was shared
    /// before, and sharing starts if it wasn't on. A folder among them downloads as a zip of what's in it.
    /// </summary>
    Task ShareAsync(IReadOnlyList<string> paths);
}
