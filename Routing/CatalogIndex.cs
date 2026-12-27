using System;
using System.Security.Cryptography;
using System.Text;

namespace Routing;

internal static class CatalogIndex
{
    // Stock Inventor 2026 ContentTreeViewNode.InternalName values also cover translated installations.
    private static readonly System.Collections.Generic.Dictionary<string,string> Excluded =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["Sheet Metal"]="21944ee9-ad4d-44c9-9b1e-873eb7935d2a",
            ["Fasteners"]="e4da775c-781d-43d5-af7c-5136215cf5a6",
            ["Structural Shapes"]="089c4875-fa83-4c05-b084-43b9cc11f5ed",
            ["Features"]="6c18f29a-e484-4d57-9b39-718b4a0816c0",
            ["IDF"]="690189fb-5335-48bc-ba8f-fa4ddabb13bb",
            ["Other Parts"]="5aa15e00-363f-49f2-933f-16f664388e3f",
            ["Shaft Parts"]="7f7aeb1f-a693-4053-b835-cee3144e0d98"
        };

    internal static bool Skip(string name,string? id=null) =>
        Excluded.ContainsKey(name.Trim()) || (id!=null &&
            System.Linq.Enumerable.Contains(Excluded.Values,id.Trim('{','}'),StringComparer.OrdinalIgnoreCase));

    internal static bool ExcludedPath(string path) =>
        Array.Exists(path.Split(':','/','\\'),name=>Skip(name));

    internal static string Key(params string[] fields)
    {
        using var hash=SHA256.Create();
        return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(string.Join("\0",fields)))).Replace("-","");
    }
}