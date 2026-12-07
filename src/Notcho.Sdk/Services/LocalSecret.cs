namespace Notcho.Services;

/// <summary>
/// A secret that belongs to this computer alone, such as a pairing's token hashes: never put in a backup, and passed over
/// when one that has it is restored (one from before it was marked, or made by hand). A chip registers one per name in
/// its services.
/// </summary>
/// <param name="Key">The name it's kept under in <see cref="Secrets"/>, or the start of the names, with <paramref name="IsPrefix"/>.</param>
/// <param name="IsPrefix">Every name starting with <paramref name="Key"/>: one per paired device, say.</param>
public sealed record LocalSecret(string Key, bool IsPrefix = false);

/// <summary>
/// This computer's identity for something others pair with (a certificate, a long-term key): backed up, but restored
/// only where there's none yet, as replacing one would break every pairing made with it. A chip registers one per name.
/// </summary>
/// <param name="Key">The name it's kept under in <see cref="Secrets"/>.</param>
public sealed record PairingIdentity(string Key);
