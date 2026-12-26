using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;

namespace Routing;

// Only category navigation metadata is persisted. Inventor remains the source of every member.
[DataContract]
internal sealed class CatalogCategory
{
    [DataMember] public string Category { get; set; }="";
    [DataMember] public string[] PathIds { get; set; }=Array.Empty<string>();
    [DataMember] public string[] Libraries { get; set; }=Array.Empty<string>();
    [DataMember] public int Count { get; set; }
}

internal static class CatalogIndex
{
    private const int Limit=8*1024*1024;
    private static DataContractJsonSerializer Serializer() => new(typeof(CatalogCategory[]),
        new DataContractJsonSerializerSettings { MaxItemsInObjectGraph=250000 });

    internal static string Key(params string[] fields)
    {
        using var hash=SHA256.Create();
        return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(string.Join("\0",fields)))).Replace("-","");
    }

    internal static CatalogCategory[]? Read(string file)
    {
        try
        {
            var info=new FileInfo(file);
            if(!info.Exists || info.Length>Limit || info.LastWriteTimeUtc<DateTime.UtcNow.AddDays(-1) ||
                (info.Attributes & FileAttributes.ReparsePoint)!=0) return null;
            using var stream=info.OpenRead();
            var entries=Serializer().ReadObject(stream) as CatalogCategory[];
            if(entries==null || entries.Length==0 || entries.Any(c=>c==null || string.IsNullOrWhiteSpace(c.Category) ||
                c.PathIds==null || c.PathIds.Length>128 || c.PathIds.Any(string.IsNullOrEmpty) ||
                c.Libraries==null || c.Libraries.Any(l=>l==null) || c.Count<=0)) return null;
            return entries;
        }
        catch(Exception ex) when(ex is IOException || ex is UnauthorizedAccessException || ex is SerializationException ||
            ex is System.Xml.XmlException || ex is FormatException || ex is ArgumentException) { return null; }
    }

    internal static void Save(string file,CatalogCategory[] entries)
    {
        string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                Serializer().WriteObject(stream,entries);
                if(stream.Length>Limit) return;
            }
            if(File.Exists(file)) File.Replace(temp,file,null);
            else File.Move(temp,file);
        }
        finally { if(File.Exists(temp)) File.Delete(temp); }
    }
}
