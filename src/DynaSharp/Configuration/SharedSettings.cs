namespace DynaSharp.Configuration;

/// <summary>
/// Reads settings that the environment and the selected profile can both give, in that order, as the AWS SDKs do. The shared files are read
/// at most once, for the first setting that the environment does not give.
/// </summary>
/// <remarks>
/// An instance is a snapshot for one lookup, such as one fetch of credentials, and not thread-safe; a lookup that comes later makes a new one,
/// so that it sees changes of the files.
/// </remarks>
/// <param name="getEnvironmentVariable">Reads an environment variable.</param>
/// <param name="readFile">Reads the shared AWS files.</param>
internal sealed class SharedSettings(Func<string, string?> getEnvironmentVariable, ReadTextFile readFile)
{
    private SelectedProfile? _selected;

    /// <summary>Gets the reader of environment variables.</summary>
    public Func<string, string?> GetEnvironmentVariable => getEnvironmentVariable;

    /// <summary>Gets the profile that <c>AWS_PROFILE</c> selects, or why there is none, reading the files on the first call. Never throws.</summary>
    public SelectedProfile Selected => _selected ??= SharedConfigFiles.SelectProfile(getEnvironmentVariable, readFile);

    /// <summary>
    /// Reads a setting: the variable, or else the setting of the selected profile. Never throws: a missing, unreadable or malformed file, or a missing
    /// profile, means that the setting is not set.
    /// </summary>
    /// <param name="variable">The environment variable.</param>
    /// <param name="setting">The lower-case name of the setting in the profile.</param>
    /// <returns>The first value that is not empty, or <see langword="null"/>.</returns>
    public string? Read(string variable, string setting) =>
        getEnvironmentVariable(variable) is { Length: > 0 } fromEnvironment ? fromEnvironment : Selected.Profile?.GetText(setting);
}
