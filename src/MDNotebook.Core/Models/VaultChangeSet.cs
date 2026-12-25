namespace Com.MdNotebook.Core.Models;

/// <summary>Debounced external changes reported by the vault watcher.</summary>
/// <param name="Paths">Vault-relative paths of changed notes, or of items that no longer exist.</param>
/// <param name="TreeChanged">Something was created, deleted or renamed.</param>
/// <param name="RequiresFullScan">The paths are not enough, e.g. a folder was moved in.</param>
public sealed record VaultChangeSet(IReadOnlyList<string> Paths, bool TreeChanged, bool RequiresFullScan);
