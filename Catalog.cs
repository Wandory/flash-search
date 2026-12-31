using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Diagnostics;
using System.Linq;
using System.Collections.Concurrent;

using System.IO.MemoryMappedFiles;

// Block layout: two offset tables, uppercase UTF-8 for Blood, then original UTF-8.
// Views live for one query only. A published block never changes.
sealed partial class Block : IDisposable {
    [DllImport("FlashCore.dll")] static extern long flash_search(IntPtr data,long size,IntPtr offsets,long n,byte[] query,long len,int[] hits,long cap);
    [DllImport("FlashCore.dll")] static extern int blood_last_trap_code();
    readonly MemoryMappedFile mapping;
    readonly string[] paths;
    readonly int[] starts;
    readonly int table,upper,original;
    public readonly int Count,Length;
    [ThreadStatic] static MemoryStream scratch;

    public string Parent(int i){return paths[i];}
    public int SizeAt(int i){return (i+1<starts.Length?starts[i+1]:Count)-starts[i];}
    public string[] Children(int d){
        int end=starts[d]+SizeAt(d);
        var names=new List<string>();
        using(var view=mapping.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read)){
            var p=view.SafeMemoryMappedViewHandle.DangerousGetHandle();
            for(int i=starts[d];i<end;i++)if(folders[i])names.Add(Name(p,i));
        }
        return names.ToArray();
    }
    public Block(List<Folder> folders,string directory) {
        var dirs=folders.Where(d=>d.Size>0).ToArray();
        paths=dirs.Select(d=>d.Path.TrimEnd('\\')+"\\").ToArray();
        starts=new int[dirs.Length];
        Count=dirs.Sum(d=>d.Size);this.folders=new System.Collections.BitArray(Count);
        table=checked((Count+1)*4);
        upper=checked(table*2);
        var buf=scratch??(scratch=new MemoryStream());
        buf.SetLength(upper);
        buf.Position=upper;

        // Keep only one group's original names during packing.
        var items=new string[dirs.Length][];
        int k=0;
        for(int i=0;i<dirs.Length;i++) {
            starts[i]=k;
            items[i]=dirs[i].Read();
            int child=0;
            foreach(string item in items[i]) {
                if(child<dirs[i].Children.Length && dirs[i].Children[child]==item){this.folders[k]=true;child++;}
                Put(buf,k++*4,(int)buf.Position-upper);
                var raw=Encoding.UTF8.GetBytes(item.ToUpperInvariant());
                buf.Write(raw,0,raw.Length);
            }
        }
        original=checked((int)buf.Position);
        Put(buf,k*4,original-upper);
        k=0;
        foreach(var batch in items) foreach(string item in batch) {
            Put(buf,table+k++*4,checked((int)buf.Position));
            var raw=Encoding.UTF8.GetBytes(item);
            buf.Write(raw,0,raw.Length);
        }
        Length=checked((int)buf.Length);
        Put(buf,table+k*4,Length);
        if(directory==null) {
            mapping=MemoryMappedFile.CreateNew(null,Length);
            using(var view=mapping.CreateViewStream()) view.Write(buf.GetBuffer(),0,Length);
        } else {
            Directory.CreateDirectory(directory);
            string path=Path.Combine(directory,Guid.NewGuid()+".map");
            var file=new FileStream(path,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.Read|FileShare.Delete,4096,FileOptions.DeleteOnClose);
            try {
                file.Write(buf.GetBuffer(),0,Length);
                file.Flush();
                mapping=MemoryMappedFile.CreateFromFile(file,null,0,MemoryMappedFileAccess.Read,HandleInheritability.None,false);
            } catch {file.Dispose();throw;}
        }
        if(buf.Capacity>4194304) scratch=null;
        for(int i=0;i<dirs.Length;i++) {
            dirs[i].Source=this;dirs[i].First=starts[i];dirs[i].Items=null;
        }
    }
    static void Put(MemoryStream buf,int at,int v) {
        byte[] b=buf.GetBuffer();
        b[at]=(byte)v;b[at+1]=(byte)(v>>8);b[at+2]=(byte)(v>>16);b[at+3]=(byte)(v>>24);
    }
    unsafe string Name(IntPtr p,int i) {
        int* offsets=(int*)((byte*)p+table);
        return Encoding.UTF8.GetString((byte*)p+offsets[i],offsets[i+1]-offsets[i]);
    }
    public string[] Read(int first,int size) {
        var result=new string[size];
        using(var view=mapping.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read)) {
            var p=view.SafeMemoryMappedViewHandle.DangerousGetHandle();
            for(int i=0;i<size;i++) result[i]=Name(p,first+i);
        }
        return result;
    }
    public void Dispose() {mapping.Dispose();}
}

class Folder {
    public string Path;
    public long Stamp;
    public string[] Items,Children;
    public Group Owner;
    public Block Source;
    public int Size,First;
    public string[] Read() {return Items??Source.Read(First,Size);}
}
class Group {
    public List<Folder> Folders=new List<Folder>();
    public Block Packed;
    public int Size;
    public void Change(Folder f,bool add) {
        if(add) {Folders.Add(f);Size+=f.Size;f.Owner=this;}
        else {Folders.Remove(f);Size-=f.Size;}
        Packed=null;
    }
}
class Catalog : IDisposable {
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    struct Entry {
        public uint flags;
        public System.Runtime.InteropServices.ComTypes.FILETIME created, accessed, written;
        public uint high, low, tag, reserved;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=260)] public string name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=14)] public string alias;
    }
    [DllImport("kernel32",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern IntPtr FindFirstFileExW(string pattern,int info,out Entry e,int search,IntPtr filter,int flags);
    [DllImport("kernel32",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool FindNextFileW(IntPtr handle,out Entry e);
    [DllImport("kernel32")] static extern bool FindClose(IntPtr h);
    [StructLayout(LayoutKind.Sequential)]
    struct Info { public uint flags,c1,c2,a1,a2,w1,w2,hi,lo; }
    [DllImport("kernel32",CharSet=CharSet.Unicode)]
    static extern bool GetFileAttributesExW(string path,int level,out Info info);
    Dictionary<string,Folder> map=new Dictionary<string,Folder>(StringComparer.OrdinalIgnoreCase);
    List<Group> groups=new List<Group>();
    List<FileSystemWatcher> watchers=new List<FileSystemWatcher>();
    ConcurrentDictionary<string,bool> pending=new ConcurrentDictionary<string,bool>(StringComparer.OrdinalIgnoreCase);
    public volatile bool verify;
    public bool dirty;
    public int skipped,unwatched;
    public long bytes;
    public int Count;
    readonly string[] roots;
    readonly string file;
    readonly CancellationToken token;
    public Catalog(string[] dirs,string cache,CancellationToken cancel) {
        roots=dirs;file=cache;token=cancel;
    }
    // Old snapshots can still be in use by a query while updates are published.
    readonly List<WeakReference<Block>> blocks=new List<WeakReference<Block>>();
    Block Pack(Group g) {
        if(g.Packed!=null) return g.Packed;
        if(blocks.Count%512==511) blocks.RemoveAll(w=>{Block b;return !w.TryGetTarget(out b);});
        g.Packed=new Block(g.Folders,file==null?null:Path.GetDirectoryName(file));
        blocks.Add(new WeakReference<Block>(g.Packed));
        return g.Packed;
    }
    public Block[] Snapshot() {
        return groups.Where(g=>g.Size>0).Select(Pack).ToArray();
    }
    void Add(Folder f) {
        var g=groups.LastOrDefault();
        if(g==null || g.Size>=12000 || g.Folders.Count>=1500) {
            if(g!=null && g.Size>0) Pack(g);
            groups.Add(g=new Group());
        }
        f.Size=f.Items.Length;
        g.Change(f,true); map.Add(f.Path,f);Count+=f.Size;
    }

    // Reuse the directory strings in mapped blocks. Only changed directories
    // need a mutable Folder and a replacement block.
    struct BaseDir { public long stamp; public Block block; public int slot; }
    Dictionary<string,BaseDir> baseline=new Dictionary<string,BaseDir>(StringComparer.OrdinalIgnoreCase);
    readonly List<Block> originals=new List<Block>();
    readonly HashSet<string> shadow=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public int Hidden {get;private set;}
    public int BaseCount {get{return originals.Count;}}
    public HashSet<string> HiddenPaths(){return new HashSet<string>(shadow,StringComparer.OrdinalIgnoreCase);}
    public Block[] LiveBlocks(){return originals.Concat(Snapshot()).ToArray();}
    static string Key(string p){return p.EndsWith(@"\")?p:p+@"\";}
    static string Dir(string p){return p.Length==3?p:p.TrimEnd('\\');}
    bool Known(string path){return map.ContainsKey(path)||(baseline.ContainsKey(Key(path))&&!shadow.Contains(Key(path)));}
    string[] HideBase(string dir){
        BaseDir entry;
        var key=Key(dir);
        if(!baseline.TryGetValue(key,out entry)||!shadow.Add(key))return null;
        dirty=true;
        if(entry.block==null)return null;
        Hidden+=entry.block.SizeAt(entry.slot);
        return entry.block.Children(entry.slot);
    }
    public void LoadBase(BinaryReader r){
        var batch=new List<Folder>();
        int size=0;
        Action pack=()=>{
            if(size==0)return;
            var b=new Block(batch,Path.GetDirectoryName(file));
            originals.Add(b);
            for(int i=0;i<batch.Count;i++)baseline.Add(b.Parent(i),new BaseDir{block=b,slot=i,stamp=batch[i].Stamp});
            size=0;batch.Clear();
        };
        int n=r.ReadInt32();
        if(n<0 || n>10000000)throw new InvalidDataException();
        baseline=new Dictionary<string,BaseDir>(n,StringComparer.OrdinalIgnoreCase);
        for(int i=0;i<n;i++){
            string path=r.ReadString();long time=r.ReadInt64();int len=r.ReadInt32();
            if(len<0||len>10000000)throw new InvalidDataException();
            if(len==0){baseline.Add(Key(path),new BaseDir{stamp=time});continue;}
            var names=new string[len];var kids=new List<string>();
            for(int j=0;j<len;j++){
                var name=r.ReadString();
                if(name.StartsWith("/",StringComparison.Ordinal)){name=name.Substring(1);kids.Add(name);}
                names[j]=name;
            }
            batch.Add(new Folder{Path=path,Size=len,Stamp=time,Items=names,Children=kids.ToArray()});
            size+=len;if(size>=24000)pack();
        }
        if(r.ReadInt32()!=1234567)throw new InvalidDataException();
        pack();
    }
    public void VerifyBase(Action pump){
        var elapsed=Stopwatch.StartNew();
        var changes=map.Keys.ToArray();
        foreach(var pair in baseline){
            token.ThrowIfCancellationRequested();
            if(elapsed.ElapsedMilliseconds>=900){pump();elapsed.Restart();}
            if(shadow.Contains(pair.Key))continue;
            Info info;
            if(!GetFileAttributesExW(Extended(pair.Key),0,out info) || (info.flags&1040)!=16 ||
                (((long)info.w2<<32)|info.w1)!=pair.Value.stamp)Refresh(Dir(pair.Key),false,n=>{});
        }
        foreach(var key in changes){
            token.ThrowIfCancellationRequested();
            Folder old;Info info;
            if(!map.TryGetValue(key,out old))continue;
            if(!GetFileAttributesExW(Extended(key),0,out info)||(info.flags&1040)!=16||
                (((long)info.w2<<32)|info.w1)!=old.Stamp)Refresh(key,false,n=>{});
        }
    }
    void Drop(string path) {
        Folder f;
        if(!map.TryGetValue(path,out f)){
            var kids=HideBase(path);
            if(kids!=null)foreach(var kid in kids)Drop(Join(path,kid));
            return;
        }
        map.Remove(path);f.Owner.Change(f,false);Count-=f.Size;dirty=true;
        foreach(var name in f.Children) Drop(Join(path,name));
    }
    static string Join(string dir,string name) {return dir.TrimEnd('\\')+"\\"+name;}
    static string Extended(string path) {return path.StartsWith(@"\\")?@"\\?\UNC\"+path.Substring(2):@"\\?\"+path;}
    public void Refresh(string path,bool full,Action<int> report) {
        var stack=new Stack<string>();stack.Push(path);
        var timer=Stopwatch.StartNew();
        while(stack.Count>0) {
            token.ThrowIfCancellationRequested();
            string dir=stack.Pop();
            if(file!=null && dir.Equals(Path.GetDirectoryName(file),StringComparison.OrdinalIgnoreCase)) continue;
            if(timer.ElapsedMilliseconds>300) {report(Count);timer.Restart();}
            Info info;
            if(!GetFileAttributesExW(Extended(dir),0,out info) || (info.flags&1040)!=16) {
                skipped++;Drop(dir);continue;
            }
            long stamp=((long)info.w2<<32)|info.w1;
            Folder old;
            map.TryGetValue(dir,out old);
            if(full && old!=null && old.Stamp==stamp) {
                foreach(string child in old.Children) stack.Push(Join(dir,child));
                continue;
            }
            Entry e;
            IntPtr h=FindFirstFileExW(Extended(Join(dir,"*")),1,out e,0,IntPtr.Zero,2);
            if(h==new IntPtr(-1)) {skipped++;Drop(dir);continue;}
            var names=new List<string>();var children=new List<string>();
            try {
                do {
                    if(e.name=="." || e.name=="..") continue;
                    names.Add(e.name);
                    if((e.flags&1040)==16) children.Add(e.name);
                    else if((e.flags&1040)==1040) skipped++;
                } while(FindNextFileW(h,out e));
                if(Marshal.GetLastWin32Error()!=18) {skipped++;continue;}
            } finally {FindClose(h);}
            if(old==null){
                var previous=HideBase(dir);
                if(previous!=null)foreach(string gone in previous.Except(children,StringComparer.Ordinal))Drop(Join(dir,gone));
            }
            if(old!=null) {
                foreach(string gone in old.Children.Except(children,StringComparer.Ordinal)) Drop(Join(dir,gone));
                old.Owner.Change(old,false);map.Remove(dir);Count-=old.Size;
            }
            Add(new Folder{Path=dir,Stamp=stamp,Items=names.ToArray(),Children=children.ToArray()});
            dirty=true;
            foreach(string name in children) {
                string child=Join(dir,name);
                if(full || !Known(child)) stack.Push(child);
            }
        }
    }
    void Queue(string path) {

        int i=path.LastIndexOf('\\');
        if(i<0) return;
        string parent=path.Substring(0,i==2?3:i);
        if(file!=null && parent.Equals(Path.GetDirectoryName(file),StringComparison.OrdinalIgnoreCase)) return;
        if(pending.Count>8192){verify=true;return;}
        pending[parent]=true;
    }
    public void Watch() {
        foreach(string root in roots) try {
            var w=new FileSystemWatcher(root){IncludeSubdirectories=true,InternalBufferSize=65536,
                NotifyFilter=NotifyFilters.FileName|NotifyFilters.DirectoryName};
            watchers.Add(w);
            w.Created+=(s,e)=>Queue(e.FullPath);
            w.Deleted+=(s,e)=>Queue(e.FullPath);
            w.Renamed+=(s,e)=>{Queue(e.OldFullPath);Queue(e.FullPath);};
            w.Error+=(s,e)=>{verify=true;if(!(e.GetException() is InternalBufferOverflowException))Interlocked.Increment(ref unwatched);};
            w.EnableRaisingEvents=true;
        } catch {unwatched++;}
    }
    public bool Update(Action<int> report) {
        bool changed=verify;verify=false;
        if(changed) foreach(var r in roots) Refresh(r,true,report);
        return Drain() || changed;
    }
    public bool Drain(){
        bool changed=false;
        foreach(var path in pending.Keys) {
            bool ignored;
            if(pending.TryRemove(path,out ignored) && Known(path)) {
                Refresh(path,false,n=>{});changed=true;
            }
        }
        return changed;
    }
    public bool Load() {
        if(file==null || !File.Exists(file)) return false;
        try {
            using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
            using(var r=new BinaryReader(new BufferedStream(new GZipStream(stream,CompressionMode.Decompress),131072))) {
                if(r.ReadString()!="Flash3"+string.Join("|",roots)) return false;
                int n=r.ReadInt32();
                for(int i=0;i<n;i++) {
                    token.ThrowIfCancellationRequested();
                    var f=new Folder{Path=r.ReadString(),Stamp=r.ReadInt64()};
                    var children=new List<string>();
                    int size=r.ReadInt32();
                    if(size<0 || size>10000000) throw new InvalidDataException();
                    f.Items=new string[size];
                    for(int j=0;j<size;j++) {
                        string name=r.ReadString();
                        if(name.StartsWith("/")) {name=name.Substring(1);children.Add(name);}
                        f.Items[j]=name;
                    }
                    f.Children=children.ToArray();Add(f);
                }
                if(r.ReadInt32()!=1234567) throw new InvalidDataException();
            }
            bytes=new FileInfo(file).Length;return true;
        } catch(OperationCanceledException){throw;} catch {map.Clear();groups.Clear();Count=0;return false;}
    }
    public void Save() {
        if(file==null || !dirty) return;
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        string temp=file+"."+Guid.NewGuid()+".tmp";
        try {
            using(var w=new BinaryWriter(new GZipStream(File.Create(temp),CompressionLevel.Fastest))) {
                w.Write("Flash3"+string.Join("|",roots));w.Write(map.Count);
                foreach(var f in map.Values) {
                    token.ThrowIfCancellationRequested();
                    w.Write(f.Path);w.Write(f.Stamp);w.Write(f.Size);
                    int i=0;
                    foreach(string name in f.Read()) {
                        if(i<f.Children.Length && f.Children[i]==name) {w.Write("/"+name);i++;}
                        else w.Write(name);
                    }
                }
                w.Write(1234567);
            }
            token.ThrowIfCancellationRequested();
            if(File.Exists(file)) File.Replace(temp,file,null);else File.Move(temp,file);
            bytes=new FileInfo(file).Length;dirty=false;
        } finally {if(File.Exists(temp)) File.Delete(temp);}
    }
    public void Dispose() {
        foreach(var w in watchers) w.Dispose();
        foreach(var b in originals)b.Dispose();
        foreach(var weak in blocks) {
            Block b;
            if(weak.TryGetTarget(out b)) b.Dispose();
        }
        blocks.Clear();originals.Clear();baseline.Clear();map.Clear();groups.Clear();
    }
}



