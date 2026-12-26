using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Routing;

// Accept normal Windows project drives and UNC shares, never device paths or data streams.
internal static class CadPath
{
    private static readonly Regex Device=new(
        @"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|COM[1-9¹²³]|LPT[1-9¹²³]) *(\.|$)",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);

    internal static void CheckName(string name)
    {
        if(string.IsNullOrWhiteSpace(name) || name.Length>255 || name.EndsWith(".") || name.EndsWith(" ") ||
            name.IndexOfAny(Path.GetInvalidFileNameChars())>=0 || Device.IsMatch(name) ||
            name.Any(c=>char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format))
            throw new ArgumentException("Choose a valid Windows filename without a folder path.");
    }

    internal static string Check(string file,string extension)
    {
        if(string.IsNullOrWhiteSpace(file) || !Path.IsPathRooted(file) ||
            !string.Equals(Path.GetExtension(file),extension,StringComparison.OrdinalIgnoreCase))
            throw new IOException("Choose an absolute "+extension+" path.");
        bool unc=file.StartsWith(@"\\",StringComparison.Ordinal);
        if(!unc && (file.Length<4 || file[1]!=':' || file[2]!='\\' || !char.IsLetter(file[0])))
            throw new IOException("Choose an absolute drive or project share path.");
        var parts=file.Substring(unc ? 2 : 3).Split('\\');
        if(unc && parts.Length<3) throw new IOException("Missing project share or filename.");
        foreach(var part in parts) CheckName(part);
        if(!string.Equals(Path.GetFullPath(file),file,StringComparison.OrdinalIgnoreCase))
            throw new IOException("Use a direct path to the CAD file.");
        return file;
    }

    internal static void NewFile(string file,string extension)
    {
        Check(file,extension);
        if(!Directory.Exists(Path.GetDirectoryName(file)))
            throw new DirectoryNotFoundException("The destination folder is unavailable.");
        try { File.GetAttributes(file); }
        catch(FileNotFoundException) { return; }
        throw new IOException("The destination already exists. Choose a new filename.");
    }

    internal static void Existing(string file,string extension)
    {
        Check(file,extension);
        if((File.GetAttributes(file)&(FileAttributes.ReparsePoint|FileAttributes.Directory|FileAttributes.Device))!=0)
            throw new IOException("Choose a regular CAD file rather than a link or device.");
    }
}
