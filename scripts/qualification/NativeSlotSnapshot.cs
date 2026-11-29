using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;

public static class NativeSlotSnapshot
{
    private static string[] Words(string value) => value.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
    private static string Read(string path) => File.ReadAllText(path).Trim();
    private static string Optional(string path) {
        try {return Read(path);} catch (IOException) {return null;} catch(UnauthorizedAccessException) {return null;}
    }
    private static Dictionary<string,long> Kv(string path) {
        var result=new Dictionary<string,long>();
        foreach (var line in File.ReadLines(path)) {
            var parts=Words(line);
            if(parts.Length==2 && long.TryParse(parts[1],out var value)) result[parts[0]]=value;
        }
        return result;
    }
    private static object Vectors(string path) {
        var input=Optional(path);
        if(string.IsNullOrWhiteSpace(input)) return null;
        var lines=input.Split('\n');var names=Words(lines[0]);if(names.Length==0 || names.Any(s=>!s.StartsWith("CPU"))) return null;
        var totals=new long[names.Length];var parsed=0;
        foreach(var line in lines.Skip(1)) {
            var parts=Words(line);
            if(parts.Length<=names.Length) continue;
            var counts=new long[names.Length];bool valid=true;
            for(int i=0;i<names.Length;i++) if(!long.TryParse(parts[i+1],out counts[i])) {valid=false;break;}
            if(!valid) continue;for(int i=0;i<names.Length;i++) totals[i]+=counts[i];parsed++;
        }
        return parsed==0 ? null : new {names,totals,vectorRows=parsed};
    }
    private static Dictionary<string,object> Stats(string dir) {
        var raw=Read(dir+"/stat");var at=raw.LastIndexOf(')');var fields=Words(raw.Substring(at+2));
        var mask="";long voluntary=-1,involuntary=-1;
        foreach(var line in File.ReadLines(dir+"/status")){
            if(line.StartsWith("Cpus_allowed_list:")) mask=line.Substring(line.IndexOf(':')+1).Trim();
            else if(line.StartsWith("voluntary_ctxt_switches:")) voluntary=long.Parse(Words(line)[1]);
            else if(line.StartsWith("nonvoluntary_ctxt_switches:")) involuntary=long.Parse(Words(line)[1]);
        }
        var sched=Optional(dir+"/schedstat");
        var v=sched==null ? null : Words(sched).Select(long.Parse).ToArray();
        if(mask.Length==0 || voluntary<0 || involuntary<0 || (v!=null && v.Length!=3))throw new IOException("Invalid task counters "+dir);
        return new Dictionary<string,object> {{"start",long.Parse(fields[19])},{"mask",mask},{"user",long.Parse(fields[11])},
            {"system",long.Parse(fields[12])},{"cpu",int.Parse(fields[36])},{"voluntary",voluntary},{"involuntary",involuntary},{"sched",v}};
    }
    private static object Group(int pid,string expectedContainer) {
        var baseDir="/proc/"+pid;var path=File.ReadLines(baseDir+"/cgroup").Single(s=>s.StartsWith("0::")).Substring(3);
        var root=Path.GetFullPath("/sys/fs/cgroup/"+path.TrimStart('/'));
        if(root!="/sys/fs/cgroup" && !root.StartsWith("/sys/fs/cgroup/",StringComparison.Ordinal))throw new IOException("Invalid cgroup");
        if(expectedContainer!=null && !path.Contains(expectedContainer,StringComparison.Ordinal))throw new IOException("Container cgroup identity differs");
        var leaders=new Dictionary<string,object>();var unavailable=0;
        if(expectedContainer!=null){
            foreach(var id in File.ReadLines(root+"/cgroup.procs")) {
                try {leaders[id]=Stats("/proc/"+id);}catch(IOException){unavailable++;}catch(UnauthorizedAccessException){unavailable++;}
            }
        }
        string parent=root;string effective=Optional(parent+"/cpuset.cpus.effective");
        while(string.IsNullOrWhiteSpace(effective) && parent!="/sys/fs/cgroup") {
            parent=Path.GetDirectoryName(parent);effective=Optional(parent+"/cpuset.cpus.effective");
        }
        if(string.IsNullOrWhiteSpace(effective)) throw new IOException("Could not read cpuset for "+path);
        return new {path,effective,effectiveSource=parent,stat=Kv(root+"/cpu.stat"),pressure=Optional(root+"/cpu.pressure"),
            max=Optional(root+"/cpu.max"),leaders,unavailable,container=expectedContainer};
    }
    private static object Role(int pid,string expectedContainer,bool allThreads) {
        var root="/proc/"+pid;var main=Stats(root);var threads=new Dictionary<string,object>();var lost=0;
        if(allThreads) foreach(var t in Directory.EnumerateDirectories(root+"/task")) {
            try {threads[Path.GetFileName(t)]=Stats(t);}catch(IOException){lost++;}catch(UnauthorizedAccessException){lost++;}
        }
        return new {pid,comm=Read(root+"/comm"),main,threads,lost,group=Group(pid,expectedContainer)};
    }
    public static object Capture(int gateway,int provider,int driver,int pg,string pgId,int redis,string redisId) {
        long before=Stopwatch.GetTimestamp();var cpu=new Dictionary<string,long[]>();var global=new Dictionary<string,long>();
        foreach(var line in File.ReadLines("/proc/stat")) {
            var f=Words(line);
            if(f.Length<2)continue;
            if(f[0].StartsWith("cpu") && f[0].Length>3)cpu[f[0].Substring(3)]=f.Skip(1).Take(8).Select(long.Parse).ToArray();
            else if(f[0]=="intr" || f[0]=="ctxt" || f[0]=="softirq" || f[0]=="processes")global[f[0]]=long.Parse(f[1]);
        }
        var roles=new Dictionary<string,object>{
            {"gateway",Role(gateway,null,true)},{"provider",Role(provider,null,true)},{"driver",Role(driver,null,false)},
            {"postgres",Role(pg,pgId,false)},{"redis",Role(redis,redisId,false)}};
        var irqs=Vectors("/proc/interrupts");var soft=Vectors("/proc/softirqs");long end=Stopwatch.GetTimestamp();
        return new {version=1,boot=Read("/proc/sys/kernel/random/boot_id"),before,end,frequency=Stopwatch.Frequency,
            cpu,global,irqs,soft,roles};
    }
}
