using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows.Forms;
using App=Inventor.Application;

namespace Routing;

internal sealed record FamilyEntry(string Category,string Library,string Organization,string Standard,string Name,string Id)
{
    internal string Specification => string.IsNullOrWhiteSpace(Standard) ? Organization : Standard;
    public override string ToString()=>Name+"   ·   "+Library;
    internal bool Hygienic
    {
        get
        {
            string label=(Organization+" "+Standard+" "+Name).Replace(" ","").Replace("-","").ToUpperInvariant();
            return new[]{"EN10357","DIN11850","DIN11852","DIN11864","DIN11866","DIN32676","ISO2037","ASMEBPE","HYGIENIC","SANITARY","ASEPTIC"}
                .Any(label.Contains);
        }
    }
}

internal sealed record SizeEntry(string Label,string Id)
{
    public override string ToString()=>Label;
}

internal static class Store
{
    internal static T? Read<T>(string path) where T:class
    {
        try
        {
            var f=new FileInfo(path);
            if(!f.Exists || f.Length>64000000 || (f.Attributes&FileAttributes.ReparsePoint)!=0) return null;
            using var input=f.OpenRead();
            return JsonSerializer.Deserialize<T>(input);
        }
        catch(Exception ex) when(ex is IOException or JsonException or UnauthorizedAccessException)
        { Trace.WriteLine(ex); return null; }
    }

    internal static void Write<T>(string path,T data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                JsonSerializer.Serialize(stream,data);
                if(stream.Length>64000000) throw new IOException("Routing library exceeds the local index limit.");
            }
            File.Move(temp,path,true);
        }
        finally { if(File.Exists(temp)) File.Delete(temp); }
    }
}

internal sealed class RoutingLibrary
{
    private sealed record Index(Guid Revision,FamilyEntry[] Families,int Schema=0);
    private const int Schema=3;
    private readonly App app;
    private readonly string root;
    private string FileName=>Path.Combine(root,"Families.json");
    private Index? index;
    internal FamilyEntry[] Families=>index?.Families ?? Array.Empty<FamilyEntry>();
    internal string CustomFile=>Path.Combine(root,"Custom.json");
    internal string Key { get; }
    internal RoutingLibrary(App app,string key)
    {
        this.app=app;
        Key=key;
        root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "InventorRouting","Library-v1",CatalogIndex.Key(key));
        index=Store.Read<Index>(FileName);
        if(index?.Schema!=Schema || index.Families==null || index.Families.Any(f=>f==null || string.IsNullOrEmpty(f.Id) ||
            f.Category==null || CatalogIndex.ExcludedPath(f.Category) || f.Name==null || f.Library==null || f.Standard==null || f.Organization==null)) index=null;
    }

    internal bool Ensure(IWin32Window owner,bool refresh=false)
    {
        if(!refresh && Families.Length>0)return true;
        var entries=new List<FamilyEntry>();
        using var progress=new LibraryScan("Update Content Center",Scan(entries));
        if(progress.ShowDialog(owner)!=DialogResult.OK) return false;
        if(entries.Count==0) throw new InvalidOperationException("No families available. Check the active project and Vault connection.");
        var next=new Index(Guid.NewGuid(),entries.ToArray(),Schema);
        Store.Write(FileName,next);
        index=next;
        return true;
    }

    private IEnumerable<string> Scan(List<FamilyEntry> entries)
    {
        var pending=new Stack<Inventor.ContentTreeViewNode>();
        pending.Push(app.ContentCenter.TreeViewTopNode);
        while(pending.Count>0)
        {
            var node=pending.Pop();
            foreach(Inventor.ContentTreeViewNode child in node.ChildNodes)
                if(!CatalogIndex.Skip(child.DisplayName,child.InternalName)) pending.Push(child);
            var families=node.Families;
            if(families.Count==0) continue;
            string category=node.FullTreeViewPath;
            bool fitting=FinishSources.Kinds.Any(kind=>FinishPolicy.Category(category,kind));
            foreach(Inventor.ContentFamily family in families)
            {
                entries.Add(new FamilyEntry(category,family.LibraryName??"",fitting ? family.StandardOrganization??"" : "",
                    fitting ? family.Standard??"" : "",family.DisplayName??"",family.ContentIdentifier));
                yield return $"{entries.Count:N0} families    ·    {category}";
            }
        }
    }

    internal Inventor.ContentFamily Resolve(FamilyEntry entry)
    {
        if(app.ContentCenter.GetContentObject(entry.Id) is not Inventor.ContentFamily family ||
            family.LibraryName!=entry.Library || family.ContentIdentifier!=entry.Id || family.DisplayName!=entry.Name)
            throw new InvalidOperationException("Family unavailable or changed. Use Update Content Center.");
        return family;
    }

    internal SizeEntry[] Sizes(FamilyEntry entry,Inventor.ContentFamily family)
    {
        string file=Path.Combine(root,"Sizes",CatalogIndex.Key(entry.Id,entry.Library)+".json");
        var saved=Store.Read<SizeTable>(file);
        if(saved!=null && saved.Revision==index!.Revision && saved.Rows!=null &&
           saved.Rows.All(r=>r!=null && !string.IsNullOrWhiteSpace(r.Id) && r.Label!=null)) return saved.Rows;
        var rows=new CatalogFamily(family,entry.Category).Members()
            .Select(r=>new SizeEntry(r.ToString(),r.Row.ContentIdentifier)).ToArray();
        Store.Write(file,new SizeTable(index!.Revision,rows));
        return rows;
    }
    private sealed record SizeTable(Guid Revision,SizeEntry[] Rows);

    internal CatalogRow Row(FamilyEntry entry,SizeEntry size)
    {
        if(app.ContentCenter.GetContentObject(size.Id) is not Inventor.ContentTableRow row ||
           row.IsSuppressed || row.Parent.ContentIdentifier!=entry.Id || row.Parent.LibraryName!=entry.Library)
            throw new InvalidOperationException("Size unavailable. Use Update Content Center.");
        return new CatalogRow(row,size.Label);
    }
}

// Inventor COM stays on the host UI thread. Only complete scans replace the previous index.
internal sealed class LibraryScan : Form
{
    private readonly Timer timer=new(){Interval=15};
    private readonly IEnumerator<string> work;
    private readonly Label status=new(){Dock=DockStyle.Fill,Padding=new Padding(16),UseMnemonic=false};
    private bool busy,cancel;
    internal LibraryScan(string title,IEnumerable<string> steps)
    {
        Text=title; Width=550; Height=170; ShowInTaskbar=false; StartPosition=FormStartPosition.CenterParent;
        var stop=new Button{Text="Cancel",Dock=DockStyle.Bottom,Height=38};
        Controls.Add(status); Controls.Add(stop);
        work=steps.GetEnumerator();
        CancelButton=stop;
        stop.Click+=(_,_)=>Close();
        FormClosing+=(_,e)=>{cancel=true; if(busy)e.Cancel=true;};
        Shown+=(_,_)=>timer.Start();
        timer.Tick+=(_,_)=>Tick();
    }

    private void Tick()
    {
        if(busy)return;
        busy=true;
        bool done=false;
        try
        {
            var time=Stopwatch.StartNew();
            while(!cancel && time.ElapsedMilliseconds<70)
            {
                if(!work.MoveNext()){done=true;break;}
                status.Text=work.Current;
            }
        }
        catch(Exception ex){cancel=true;MessageBox.Show(this,ex.Message,Text);}
        finally{busy=false;}
        if(done || cancel){timer.Stop();DialogResult=cancel?DialogResult.Cancel:DialogResult.OK;}
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing){timer.Dispose();work.Dispose();}
        base.Dispose(disposing);
    }
}