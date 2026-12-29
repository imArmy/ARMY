using System.IO;
using System.Xml;
using System.Xml.Linq;

namespace ARMY.Engine;

public sealed record XboxPackageApplication(
    string? Id,
    string? Executable,
    string? EntryPoint);

public sealed record XboxPackageLayoutReport(
    string RootDirectory,
    bool HasGameOsXvd,
    bool HasMicrosoftGameConfig,
    bool HasAppxManifest,
    string? PackageName,
    string? ProcessorArchitecture,
    XvdHeaderInspection? GameOsXvdHeader,
    IReadOnlyList<XboxPackageApplication> Applications,
    IReadOnlyList<string> TopLevelFiles,
    IReadOnlyList<string> ExecutableCandidates,
    IReadOnlyList<string> Warnings)
{
    public bool LooksLikeXboxGdkPackage =>
        HasGameOsXvd || HasMicrosoftGameConfig || HasAppxManifest;
}

/// <summary>
/// Read-only structural inspection for an extracted Xbox/GDK game directory.
/// It never mounts XVD images, extracts archives, executes binaries, or loads DLLs.
/// </summary>
public sealed class XboxPackageLayoutInspector
{
    private const long MaximumManifestBytes = 2 * 1024 * 1024;
    private const int MaximumReportedFiles = 4096;

    public XboxPackageLayoutReport Inspect(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
            throw new ArgumentException("A game directory is required.", nameof(directory));

        var root = Path.GetFullPath(directory);
        if (!Directory.Exists(root))
            return new XboxPackageLayoutReport(root, false, false, false, null, null, null,
                [], [], [], ["The selected directory does not exist."]);

        var warnings = new List<string>();
        var files = new List<string>();
        try
        {
            foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.TopDirectoryOnly)
                         .Take(MaximumReportedFiles + 1))
                files.Add(Path.GetFileName(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            warnings.Add("The top-level directory could not be fully enumerated: " + ex.Message);
        }

        if (files.Count > MaximumReportedFiles)
        {
            files.RemoveRange(MaximumReportedFiles, files.Count - MaximumReportedFiles);
            warnings.Add($"The top-level file list was capped at {MaximumReportedFiles} entries.");
        }

        var xvd = FindFile(root, files, "gameos.xvd");
        var gameConfig = FindFile(root, files, "MicrosoftGame.Config");
        var appxManifest = FindFile(root, files, "AppxManifest.xml")
                           ?? FindFile(root, files, "appxmanifest");
        var xvdHeader = xvd is null ? null : new XvdHeaderInspector().Inspect(xvd);

        string? packageName = null;
        string? architecture = null;
        var applications = new List<XboxPackageApplication>();

        if (appxManifest is not null)
        {
            try
            {
                var document = LoadSafeXml(appxManifest);
                var identity = document.Descendants().FirstOrDefault(e => e.Name.LocalName == "Identity");
                packageName = Attribute(identity, "Name");
                architecture = Attribute(identity, "ProcessorArchitecture");

                foreach (var app in document.Descendants().Where(e => e.Name.LocalName == "Application"))
                {
                    applications.Add(new XboxPackageApplication(
                        Attribute(app, "Id"),
                        Attribute(app, "Executable"),
                        Attribute(app, "EntryPoint")));
                }

                if (applications.Count == 0)
                    warnings.Add("The Appx manifest was read, but contains no Application element.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException or InvalidOperationException)
            {
                warnings.Add("The Appx manifest could not be safely parsed: " + ex.Message);
            }
        }

        if (gameConfig is not null)
        {
            try
            {
                _ = LoadSafeXml(gameConfig);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException or InvalidOperationException)
            {
                warnings.Add("MicrosoftGame.Config could not be safely parsed as XML: " + ex.Message);
            }
        }

        var executableCandidates = new List<string>();
        foreach (var name in files)
        {
            var path = Path.Combine(root, name);
            if (string.Equals(Path.GetExtension(name), ".exe", StringComparison.OrdinalIgnoreCase) ||
                HasMzHeader(path))
                executableCandidates.Add(name);
        }

        if (xvd is not null && xvdHeader?.IsRecognized == true)
            warnings.Add("gameos.xvd header metadata was read, but its payload was not decrypted and the XVD was not mounted; internal files remain unknown.");
        else if (xvd is not null)
            warnings.Add("gameos.xvd was detected, but its header could not be recognized; the XVD was not mounted or decrypted, so internal files remain unknown.");
        if (applications.Any(a => !string.IsNullOrWhiteSpace(a.Executable)))
            warnings.Add("Manifest executable paths are declarations only; the referenced files have not been validated or executed.");
        if (executableCandidates.Count == 0)
            warnings.Add("No top-level MZ/EXE executable candidate was found. A console executable may be inside an XVD/container.");

        return new XboxPackageLayoutReport(
            root, xvd is not null, gameConfig is not null, appxManifest is not null,
            packageName, architecture, xvdHeader, applications, files.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray(),
            executableCandidates.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray(), warnings);
    }

    private static XDocument LoadSafeXml(string path)
    {
        var info = new FileInfo(path);
        if (info.Length <= 0 || info.Length > MaximumManifestBytes)
            throw new XmlException("Manifest size is empty or exceeds the 2 MiB safety limit.");

        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = MaximumManifestBytes,
            MaxCharactersFromEntities = 0,
            IgnoreComments = true,
            IgnoreWhitespace = true
        };

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var reader = XmlReader.Create(stream, settings);
        return XDocument.Load(reader, LoadOptions.None);
    }

    private static string? FindFile(string root, IEnumerable<string> names, string expected)
    {
        var match = names.FirstOrDefault(name => string.Equals(name, expected, StringComparison.OrdinalIgnoreCase));
        return match is null ? null : Path.Combine(root, match);
    }

    private static string? Attribute(XElement? element, string name) =>
        element?.Attributes().FirstOrDefault(a => string.Equals(a.Name.LocalName, name, StringComparison.OrdinalIgnoreCase))
            ?.Value;

    private static bool HasMzHeader(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length < 2) return false;
            return stream.ReadByte() == 'M' && stream.ReadByte() == 'Z';
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}