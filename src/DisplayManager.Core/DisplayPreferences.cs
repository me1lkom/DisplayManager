namespace DisplayManager.Core;

internal sealed class DisplayPreferences(string directory)
{
    private static readonly StringComparer Identity = StringComparer.OrdinalIgnoreCase;
    private string ProfileFile => Path.Combine(directory, "profiles.json");
    private string AliasFile => Path.Combine(directory, "display-aliases.json");

    public DisplayProfile[] ReadProfiles()
    {
        var document = ReadOptional<ProfileDocument>(ProfileFile, new(1, []));
        if (document is not { Version: 1, Profiles: not null })
            throw new InvalidOperationException("The profile file is invalid or uses an unsupported version.");

        var ids = new HashSet<Guid>();
        var names = new HashSet<string>(Identity);
        foreach (var profile in document.Profiles)
        {
            if (profile is null || !ids.Add(profile.Id) || !names.Add(profile.Name))
                throw new InvalidOperationException("The profile file contains missing or duplicate profiles.");
            profile.Check();
        }
        return document.Profiles;
    }

    public void Add(DisplayProfile profile) => EditProfiles(null, _ => profile);

    public void Rename(Guid id, string name) =>
        EditProfiles(id, profile => profile! with { Name = LocalDisplayNames.Normalize(name) });

    public void Update(Guid id, DisplayConfiguration configuration) =>
        EditProfiles(id, profile => DisplayProfile.Capture(id, profile!.Name, configuration));

    public void Delete(Guid id) => EditProfiles(id, _ => null);

    public Dictionary<string, string> ReadAliases()
    {
        var document = ReadOptional<AliasDocument>(AliasFile, new(1, []));
        if (document is not { Version: 1, Aliases: not null })
            throw new InvalidOperationException("The display name file is invalid or uses an unsupported version.");

        var aliases = new Dictionary<string, string>(Identity);
        foreach (var alias in document.Aliases)
        {
            if (alias is null || string.IsNullOrWhiteSpace(alias.DevicePath) || !LocalDisplayNames.IsValid(alias.Name)
                || !aliases.TryAdd(alias.DevicePath, alias.Name))
                throw new InvalidOperationException("The display name file contains invalid or ambiguous names.");
        }
        return aliases;
    }

    public void SetAlias(string devicePath, string? name)
    {
        if (string.IsNullOrWhiteSpace(devicePath))
            throw new InvalidOperationException("Windows did not report a unique monitor identity.");
        var aliases = ReadAliases();
        if (name is null)
            aliases.Remove(devicePath);
        else
            aliases[devicePath] = LocalDisplayNames.Normalize(name);

        Directory.CreateDirectory(directory);
        ConfigurationFile.Write(AliasFile, new AliasDocument(1,
            aliases.Select(entry => new DisplayAlias(entry.Key, entry.Value)).ToArray()), overwrite: true);
    }

    private void EditProfiles(Guid? id, Func<DisplayProfile?, DisplayProfile?> edit)
    {
        var profiles = ReadProfiles().ToList();
        int index = id is null ? -1 : profiles.FindIndex(profile => profile.Id == id);
        if (id is not null && index < 0)
            throw new InvalidOperationException("This profile is no longer saved. Refresh the profile list.");
        var replacement = edit(index < 0 ? null : profiles[index]);
        if (replacement is not null)
        {
            replacement.Check();
            if (profiles.Any(profile => profile.Id != id &&
                (profile.Id == replacement.Id || Identity.Equals(profile.Name, replacement.Name))))
                throw new InvalidOperationException("A profile with that name already exists.");
        }

        if (index < 0)
            profiles.Add(replacement!);
        else if (replacement is null)
            profiles.RemoveAt(index);
        else
            profiles[index] = replacement;

        Directory.CreateDirectory(directory);
        ConfigurationFile.Write(ProfileFile, new ProfileDocument(1, profiles.ToArray()), overwrite: true);
    }

    private static T? ReadOptional<T>(string file, T fallback)
    {
        try
        {
            return ConfigurationFile.Read<T>(file);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return fallback;
        }
    }

    private sealed record ProfileDocument(int Version, DisplayProfile[] Profiles);
    private sealed record AliasDocument(int Version, DisplayAlias[] Aliases);
    private sealed record DisplayAlias(string DevicePath, string Name);
}
