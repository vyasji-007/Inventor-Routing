using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Routing;

// Custom components remain in the folder chosen by the designer. Do not copy IAM dependencies.
internal sealed class CustomLibrary:Form
{
    private sealed record Entry(string Name,long Length,long Modified)
    {
        public override string ToString()=>Name;
    }
    private sealed record Folder(string Root,Entry[] Parts);
    private readonly string index;
    private Folder? folder;
    private readonly ListBox parts=new(){Dock=DockStyle.Fill,HorizontalScrollbar=true,IntegralHeight=false};
    private readonly Label summary=new(){Dock=DockStyle.Top,Height=65,UseMnemonic=false,AutoEllipsis=true};
    private readonly TextBox search=new(){Dock=DockStyle.Top,PlaceholderText="Filter by name or folder"};
    internal string? Selected {get;private set;}

    internal CustomLibrary(RoutingLibrary library,bool pick)
    {
        index=library.CustomFile;
        folder=Store.Read<Folder>(index);
        if(folder?.Parts==null || !Path.IsPathFullyQualified(folder.Root??"") ||
            folder.Parts.Any(p=>p==null || string.IsNullOrEmpty(p.Name)))folder=null;
        Text="Routing — Custom Library";
        Font=new Font("Segoe UI",10);StartPosition=FormStartPosition.CenterParent;ShowInTaskbar=false;
        MinimumSize=new Size(660,400);Size=new Size(800,530);Padding=new Padding(14);
        var actions=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=60,AutoSize=true};
        void Button(string title,Action action)
        {
            var button=new Button{Text=title,AutoSize=true,Height=38};
            actions.Controls.Add(button);
            button.Click+=(_,_)=>Safe(action);
        }
        Button("Choose folder…",()=>
        {
            using var chooser=new FolderBrowserDialog{Description="Choose a trusted folder with Inventor IPT or IAM components",UseDescriptionForTitle=true};
            if(chooser.ShowDialog(this)==DialogResult.OK) UpdateFolder(chooser.SelectedPath);
        });
        Button("Update Custom Library",()=>UpdateFolder(folder?.Root??throw new InvalidOperationException("Choose a folder first.")));
        if(pick)
        {
            Button("Select ends…",SelectFile);
            Button("Browse file…",()=>
            {
                using var file=new OpenFileDialog{Filter="Inventor components|*.ipt;*.iam",RestoreDirectory=true};
                if(file.ShowDialog(this)==DialogResult.OK){Selected=file.FileName;DialogResult=DialogResult.OK;}
            });
            parts.DoubleClick+=(_,_)=>Safe(SelectFile);
        }
        var close=new Button{Text=pick?"Cancel":"Close",DialogResult=DialogResult.Cancel,AutoSize=true,Height=38};
        actions.Controls.Add(close);CancelButton=close;
        Controls.Add(parts);Controls.Add(search);Controls.Add(summary);Controls.Add(actions);
        search.TextChanged+=(_,_)=>Filter();
        Filter();
    }
    private void Safe(Action action)
    {
        try{action();}catch(Exception ex){MessageBox.Show(this,ex.Message,Text);}
    }
    private void Filter()
    {
        summary.Text=folder==null?"Choose a trusted folder to index custom components.":
            $"{folder.Root}\n{folder.Parts.Length:N0} files. Check the source before opening a component.";
        parts.BeginUpdate();
        try
        {
            parts.Items.Clear();
            if(folder!=null) parts.Items.AddRange(folder.Parts.Where(p=>p.Name.Contains(search.Text,StringComparison.OrdinalIgnoreCase)).ToArray());
        }
        finally{parts.EndUpdate();}
    }
    private void UpdateFolder(string root)
    {
        var entries=new List<Entry>();
        IEnumerable<string> Scan()
        {
            var folders=new Stack<DirectoryInfo>();
            folders.Push(new DirectoryInfo(root));
            while(folders.Count!=0)
            {
                var dir=folders.Pop();
                if((dir.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("Choose a direct folder.");
                yield return dir.Name;
                foreach(var item in dir.EnumerateFileSystemInfos())
                {
                    if((item.Attributes&(FileAttributes.ReparsePoint|FileAttributes.System|FileAttributes.Hidden))!=0)continue;
                    if(item is DirectoryInfo child)
                    {
                        if(!child.Name.Equals("OldVersions",StringComparison.OrdinalIgnoreCase))folders.Push(child);
                    }
                    else if(item is FileInfo f && f.Extension.ToLowerInvariant() is ".ipt" or ".iam")
                    {
                        entries.Add(new Entry(Path.GetRelativePath(root,f.FullName),f.Length,f.LastWriteTimeUtc.Ticks));
                        yield return $"{entries.Count:N0} components";
                    }
                }
            }
        }
        using var progress=new LibraryScan("Update Custom Library",Scan());
        if(progress.ShowDialog(this)!=DialogResult.OK)return;
        var next=new Folder(root,entries.OrderBy(e=>e.Name,StringComparer.OrdinalIgnoreCase).ToArray());
        Store.Write(index,next);folder=next;Filter();
    }
    private void SelectFile()
    {
        if(folder==null || parts.SelectedItem is not Entry e) return;
        var path=Path.Combine(folder.Root,e.Name);
        if(Path.IsPathRooted(e.Name) || Path.GetRelativePath(folder.Root,path)!=e.Name ||
           e.Name.StartsWith("..",StringComparison.Ordinal) || Path.GetExtension(path).ToLowerInvariant() is not (".ipt" or ".iam"))
            throw new IOException("Invalid entry. Update Custom Library.");
        CadPath.Existing(path,Path.GetExtension(path));
        var info=new FileInfo(path);
        if(info.Length!=e.Length || info.LastWriteTimeUtc.Ticks!=e.Modified)
            throw new IOException("Component changed. Update Custom Library.");
        Selected=path;
        DialogResult=DialogResult.OK;
    }
}