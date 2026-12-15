namespace Quillwright.Diagnostics;

/// <summary>
/// Controls how a document is written.
/// </summary>
public sealed class SaveOptions
{
    /// <summary>Shared instance with default settings.</summary>
    public static SaveOptions Default { get; } = new();

    /// <summary>
    /// Writes the parts and markup that were preserved on load. Default is <see langword="true"/>.
    /// </summary>
    public bool WritePreservedContent { get; init; } = true;

    /// <summary>
    /// Writes a template when true or a document when false. By default file saves use
    /// the extension and stream saves keep the input kind.
    /// </summary>
    public bool? AsTemplate { get; init; }

    internal SaveOptions ForPath(string path, bool macros)
    {
        string extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension is not (".docx" or ".dotx" or ".docm" or ".dotm"))
            return this;

        bool template = extension is ".dotx" or ".dotm";
        if (AsTemplate.HasValue && AsTemplate.Value != template)
            throw new ArgumentException("The file extension conflicts with AsTemplate.", nameof(path));
        if (macros != (extension is ".docm" or ".dotm"))
            throw new ArgumentException("The extension must match the macro status of the output package.", nameof(path));
        return WithDefaultKind(template);
    }

    internal SaveOptions WithDefaultKind(bool template) => AsTemplate.HasValue ? this : new()
    {
        AsTemplate = template,
        Password = Password,
        UpdateModifiedTimestamp = UpdateModifiedTimestamp,
        WritePreservedContent = WritePreservedContent,
    };

    /// <summary>
    /// Updates <c>docProps/core.xml</c> modification metadata on save. Default is
    /// <see langword="true"/>; turn it off for byte-stable output in tests.
    /// </summary>
    public bool UpdateModifiedTimestamp { get; init; } = true;

    /// <summary>
    /// Locks the saved document behind a password ([MS-OFFCRYPTO] 2.3.4.10). The result is a
    /// compound file holding the encrypted package rather than the package itself, which is
    /// what Word writes and what it expects to be handed back.
    /// </summary>
    /// <remarks>
    /// This is encryption of the file, not the document protection of
    /// <see cref="Model.DocumentProtectionSettings"/>: without the password the content cannot
    /// be read at all, by Word or by anything else.
    /// </remarks>
    public string? Password { get; init; }
}
