namespace STS2SkinChanger.Catalog;

internal sealed partial class SkinCatalog
{
    internal bool CanReuseNativeCharacterResources(
        string groupId,
        string selection,
        IReadOnlyCollection<string> resourcePaths,
        Func<string, bool> isProviderPackMounted)
    {
        if (resourcePaths.Count == 0 ||
            selection.Equals(BaseOptionId, StringComparison.OrdinalIgnoreCase) ||
            !IsCharacterAppearanceGroup(groupId))
        {
            return false;
        }

        var option = Groups.FirstOrDefault(group => group.Id.Equals(groupId, StringComparison.OrdinalIgnoreCase))?
            .Options.FirstOrDefault(candidate => candidate.Id.Equals(selection, StringComparison.OrdinalIgnoreCase));
        if (option == null || RuntimeStageSources(groupId, selection).Length != 0)
            return false;

        var indexes = GetSelectionProviderIndexes(option);
        if (indexes.Count == 0 || !indexes.All(index => isProviderPackMounted(index.Archive.Path)))
            return false;

        // A private root or a remapped canonical file still needs the normal isolation path.
        // Read the same provider indexes as BuildRuntimeResourceOverlay, without reading payloads.
        foreach (var path in resourcePaths)
        {
            if ((!IsBaseGameResource(path) && !IsBaseGameResource(path + ".remap") &&
                 !IsBaseGameResource(path + ".import")) ||
                SelectedOptionProvidesResource(groupId, selection, path) ||
                (option.ManagedMonsterScene != null && path.EndsWith(".tscn", StringComparison.OrdinalIgnoreCase)) ||
                indexes.Any(index => index.Assets.ContainsKey(path) || index.Archive.Contains(path) ||
                    index.Archive.Contains(path + ".remap") || index.Archive.Contains(path + ".import")))
            {
                return false;
            }
        }

        return true;
    }
}
