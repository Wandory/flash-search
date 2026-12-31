using System;
using System.Collections.Generic;
using System.Text;
using System.IO.MemoryMappedFiles;
using System.Linq;


using System.Runtime.InteropServices;
using System.Threading;
using System.Collections.Concurrent;

sealed partial class Block {
    readonly System.Collections.BitArray folders;
    static readonly StringComparer CI=StringComparer.OrdinalIgnoreCase;
    struct Match {
        public string Name,Dir,Ext;
        public int Rank;
    }
    // A bounded max heap keeps the best names even when a later block contains the exact match.
    sealed class Best {
        public readonly Match[] items=new Match[5000];
        public int size,count;
        readonly int sort;
        public Best(int order){sort=order;}
        public int Compare(Match a,Match b){
            int d=sort==0?a.Rank.CompareTo(b.Rank):sort==2?CI.Compare(a.Ext,b.Ext):0;
            if(d==0 && sort==0)d=a.Name.Length.CompareTo(b.Name.Length);
            if(d==0)d=CI.Compare(a.Name,b.Name);
            if(d==0)d=CI.Compare(a.Dir,b.Dir);
            return d;
        }
        public void Add(Match item){
            count++;
            if(size<items.Length){
                int j=size++;
                while(j>0 && Compare(items[(j-1)/2],item)<0){items[j]=items[(j-1)/2];j=(j-1)/2;}
                items[j]=item;return;
            }
            if(Compare(items[0],item)<=0)return;
            int k=0;
            while(k*2+1<size){
                int child=k*2+1;
                if(child+1<size && Compare(items[child],items[child+1])<0)child++;
                if(Compare(items[child],item)<=0)break;
                items[k]=items[child];k=child;
            }
            items[k]=item;
        }
    }
    public static bool Link(string ext){return CI.Equals(ext,"lnk")||CI.Equals(ext,"url")||CI.Equals(ext,"appref-ms");}
    public static bool App(string ext){return CI.Equals(ext,"exe")||CI.Equals(ext,"com")||CI.Equals(ext,"msi");}
    static int Score(string name,string term,int dot,bool link,bool app){
        if(CI.Equals(name,term))return 0;
        bool stem=dot==term.Length && name.StartsWith(term,StringComparison.OrdinalIgnoreCase);
        int rank=stem?1:name.StartsWith(term,StringComparison.OrdinalIgnoreCase)?2:
            name.IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0?3:4;
        return rank*4+(link?0:app?1:2);
    }
    public static int Ranked(Block[] blocks,string term,int filter,int sort,List<string> output,HashSet<string> directories,Func<bool> stale,Func<string,string,bool> accept=null,int baseCount=0,HashSet<string> hidden=null){
        term=term.Trim();
        var query=Encoding.UTF8.GetBytes(string.Join("\0",term.ToUpperInvariant().Split((char[])null,StringSplitOptions.RemoveEmptyEntries)));
        int workers=blocks.Length<12?1:3;
        var parts=new Best[workers];
        Action<int> run=i=>{
            var best=parts[i]=new Best(sort);
            int[] hits=new int[0];
            for(int j=blocks.Length*i/workers;j<blocks.Length*(i+1)/workers;j++){
                if(stale())return;
                var b=blocks[j];
                if(query.Length>0 && hits.Length<b.Count)hits=new int[b.Count];
                using(var view=b.mapping.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read)){
                    var ptr=view.SafeMemoryMappedViewHandle.DangerousGetHandle();
                    int n=b.Count;
                    if(query.Length>0){
                        n=(int)flash_search(IntPtr.Add(ptr,b.upper),b.original-b.upper,ptr,b.Count+1,query,query.Length,hits,hits.Length);
                        if(blood_last_trap_code()!=0)throw new Exception("Ошибка ядра Blood");
                    }
                    if(term.Length==0 && sort==0 && filter==0 && best.size==5000){best.count+=n;continue;}
                    int dir=0;
                    for(int t=0;t<n;t++){
                        if((t&1023)==0 && stale())return;
                        int k=query.Length==0?t:hits[t];
                        bool folder=b.folders[k];
                        if(filter!=0 && (filter==3)!=folder)continue;
                        if(term.Length==0 && sort==0 && filter==0 && best.size==5000){best.count+=n-t;break;}
                        string name=b.Name(ptr,k);
                        int dot=folder?-1:name.LastIndexOf('.');
                        string ext=folder?null:dot<0?"":name.Substring(dot+1);
                        bool link=Link(ext),app=App(ext);
                        if((filter==1&&!link)||(filter==2&&!app))continue;
                        while(dir+1<b.starts.Length && b.starts[dir+1]<=k)dir++;
                        if(j<baseCount && hidden.Contains(b.paths[dir]))continue;
                        if(accept!=null && !accept(b.paths[dir],name))continue;
                        int rank=term.Length==0?best.count:Score(name,term,dot,link,app);
                        best.Add(new Match{Name=name,Dir=b.paths[dir],Rank=rank,Ext=ext});
                    }
                }
            }
        };
        if(workers==1)run(0);else System.Threading.Tasks.Parallel.For(0,workers,run);
        if(stale())return 0;
        var comparer=Comparer<Match>.Create(parts[0].Compare);
        foreach(var m in parts.SelectMany(b=>b.items.Take(b.size)).OrderBy(v=>v,comparer).Take(5000)){
            var path=m.Dir+m.Name;
            if(m.Ext==null)directories.Add(path);
            output.Add(path);
        }
        return parts.Sum(b=>b.count);
    }
}
