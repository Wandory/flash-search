using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Diagnostics;
using System.Text;
class Bench {
    static int Search(Catalog c,string q) {
        var paths=new List<string>();


        return Block.Ranked(c.Snapshot(),q,0,0,paths,new HashSet<string>(),()=>false);
    }
    static void Check(bool ok) {if(!ok) throw new Exception("Test failed");}
    static void Memory(string label) {
        using(var p=Process.GetCurrentProcess()) Console.WriteLine("{0}: working set {1:N1} MiB, private {2:N1} MiB, peak WS {3:N1} MiB",label,p.WorkingSet64/1048576d,p.PrivateMemorySize64/1048576d,p.PeakWorkingSet64/1048576d);
    }
    static void Main(string[] args) {
        string work=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString());
        string file=work+"\\catalog.gz",root=work+"\\tree";
        Directory.CreateDirectory(root);
        Func<Catalog> make=()=>new Catalog(new[]{root},file,CancellationToken.None);
        Action<int> nop=n=>{};
        using(var c=make()) {
            c.Watch();c.Refresh(root,true,nop);
            Directory.CreateDirectory(root+"\\folder");
            File.WriteAllText(root+"\\folder\\Отчёт.pdf","");
            Thread.Sleep(500);c.Update(nop);
            Check(Search(c,"отчЁт")==1);c.Save();var matches=new List<string>(); Block.Ranked(c.Snapshot(),"PDF",0,0,matches,new HashSet<string>(),()=>false);Check(matches.Single().EndsWith("Отчёт.pdf"));
        }
        Directory.Move(root+"\\folder",root+"\\other");
        using(var c=make()) {
            c.Watch();Check(c.Load());Check(Search(c,"folder")==1);
            c.Refresh(root,true,nop);
            Check(Search(c,"folder")==0 && Search(c,"other")==1 && Search(c,"pdf")==1);
            File.Delete(root+"\\other\\Отчёт.pdf");
            Thread.Sleep(500);c.Update(nop);Check(Search(c,"pdf")==0);
        }
        Directory.Delete(root+"\\other");Directory.Delete(root);
        if(args.Length>0 && args[0]=="million") {
            using(var w=new BinaryWriter(new System.IO.Compression.GZipStream(File.Create(file),System.IO.Compression.CompressionLevel.Fastest))) {
                w.Write("Flash3"+root);w.Write(20000);
                var rng=new Random(42);byte[] suffix=new byte[9];
                for(int i=0;i<20000;i++) {
                    w.Write(root+"\\"+i);w.Write(0L);w.Write(50);
                    for(int j=0;j<50;j++) {
                        rng.NextBytes(suffix);
                        w.Write("project_"+Convert.ToBase64String(suffix).Replace('/','_')+"_"+j+".pdf");
                    }
                }
                w.Write(1234567);
            }
            using(var c=make()) {
                var t=Stopwatch.StartNew();Check(c.Load());c.Snapshot();
                Console.WriteLine("Load {0} ms, heap {1}, disk {2}",t.ElapsedMilliseconds,GC.GetTotalMemory(true),c.bytes);
                Console.WriteLine("Mapped {0:N1} MiB",c.Snapshot().Sum(b=>(long)b.Length)/1048576d);Memory("Loaded");t.Restart();Check(Search(c,"pdf")==1000000);Console.WriteLine("All match {0} ms",t.ElapsedMilliseconds);Check(Search(c,"_37.pdf")==20000);Memory("After search");
                t.Restart();for(int i=0;i<20;i++) Search(c,"_37.pdf");
                Console.WriteLine("Search {0} ms",t.Elapsed.TotalMilliseconds/20);Thread.Sleep(1200);Memory("Idle");GC.KeepAlive(c);
            }
        } else
        if(args.Length>0) {
            root=args[0];
            using(var c=make()) {
                c.Refresh(root,true,nop);
                c.Save();Console.WriteLine("{0} entries, {1} bytes, {2} skipped",c.Count,c.bytes,c.skipped);
            }
            using(var c=make()) {
                var t=Stopwatch.StartNew();Check(c.Load());c.Snapshot();
                Console.WriteLine("Load {0} ms, heap {1}",t.ElapsedMilliseconds,GC.GetTotalMemory(true));
                t.Restart();c.Refresh(root,true,nop);Console.WriteLine("Verify {0} ms",t.ElapsedMilliseconds);
                Console.WriteLine(Search(c,"dll"));
            }
        }
        File.Delete(file);Directory.Delete(work);
        Console.WriteLine("OK");
    }
}





