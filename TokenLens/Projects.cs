using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace TokenLens;

internal sealed record ProjectUsage(string Name,long Period,long Ten,long Hour,long Today)
{
    public long Amount(int range)=>range switch {1=>Ten,2=>Hour,3=>Period,_=>Today};
    public long Forecast(int minutes,int basisMinutes)=>(long)Math.Round((basisMinutes==10?Ten:Hour)*(double)minutes/basisMinutes,MidpointRounding.AwayFromZero);
}
internal sealed record ProjectRef(string Key,string Name);
internal sealed record ProjectMeta(string Path,Guid Parent,bool Child);
internal sealed class Projects
{
    readonly string home;
    readonly Dictionary<Guid,ProjectMeta> threads=new();
    readonly Dictionary<Guid,string> names=new();
    readonly Dictionary<Guid,Guid> headerParents=new();
    readonly List<(string Root,ProjectRef Project)> roots=new();
    long loaded;
    internal Projects(string home)=>this.home=home;

    internal static string Canonical(string path)
    {
        string p=path.Trim().Replace('/','\\').TrimEnd('\\');
        if(p.StartsWith(@"\\?\UNC\",StringComparison.OrdinalIgnoreCase))return @"\\"+p[8..];
        return p.StartsWith(@"\\?\",StringComparison.Ordinal)?p[4..]:p;
    }

    // The local project directory is the identity. Two equal leaf names need not be one project.
    internal void AddRoot(string root,string id,string title)
    {
        root=Canonical(root);
        if(root.Length>0&&!string.IsNullOrWhiteSpace(title))
            roots.Add((root,new("p:"+id,title)));
    }
    internal void AddThread(Guid id,string path,Guid parent,bool child,string? name=null)
    {
        threads[id]=new(Canonical(path),parent,child);
        if(!string.IsNullOrWhiteSpace(name))names[id]=name;
    }
    internal void Bind(IReadOnlyDictionary<Guid,Session> sessions,IReadOnlyDictionary<Guid,FileInfo> files)
    {
        if(loaded==0||Environment.TickCount64-loaded>=60000)
        {
            loaded=Environment.TickCount64;
            ReadProjects();
            ReadNames();
        }
        foreach(var (id,f) in sessions)
        {
            if(threads.TryGetValue(id,out var known) && (known.Parent!=Guid.Empty||headerParents.ContainsKey(id)||
                (!known.Child&&!f.IsAgent&&names.GetValueOrDefault(id)!="Guardian review")))continue;
            if(!files.TryGetValue(id,out var file)||file.Extension==".zst")continue;
            if(f.Points.Count==0)continue;
            ReadHeader(id,file);
        }
        var sorted=roots.OrderByDescending(x=>x.Root.Length).ToList();
        var byDirectory=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(var (id,m) in threads.OrderBy(v=>v.Key))
        {
            if(m.Child||!names.TryGetValue(id,out string? name)||name=="Guardian review"||name.StartsWith("Subagent ",StringComparison.OrdinalIgnoreCase))continue;
            byDirectory.TryAdd(m.Path,name);
        }
        var shared=new Dictionary<string,ProjectRef>(StringComparer.OrdinalIgnoreCase);
        foreach(var (id,f) in sessions)
        {
            f.ConversationId=id;
            f.ConversationName=Label(id);
            if(!threads.TryGetValue(id,out var meta))continue;
            var origin=meta;
            Guid rootId=id;
            // A background task can itself belong to a spawned agent. Ordinary forks
            // remain independent even if the rollout mentions their source thread.
            if(origin.Child||headerParents.ContainsKey(id))
            {
                var seen=new HashSet<Guid>{id};
                while(true)
                {
                    var parent=headerParents.GetValueOrDefault(rootId,origin.Child?origin.Parent:Guid.Empty);
                    if(parent==Guid.Empty||!seen.Add(parent))break;
                    rootId=parent;
                    if(!threads.TryGetValue(parent,out var ancestor))break;
                    origin=ancestor;
                }
                f.ConversationId=rootId;
                f.ConversationName=Label(rootId);
            }
            string path=origin.Path.Length>0?origin.Path:meta.Path;
            if(string.IsNullOrEmpty(path))continue;
            if(!shared.TryGetValue(path,out var project))
            {
                foreach(var (root,match) in sorted)
                    if(path.Equals(root,StringComparison.OrdinalIgnoreCase)||path.StartsWith(root+"\\",StringComparison.OrdinalIgnoreCase))
                    { project=match;break; }
                if(project==null)
                {
                    string leaf=Path.GetFileName(path);
                    bool temporary=path.Contains(@"\Documents\Codex\",StringComparison.OrdinalIgnoreCase)||
                        path.Contains(@"\.chatgpt-projects\",StringComparison.OrdinalIgnoreCase);
                    if(temporary && byDirectory.TryGetValue(path,out var title))leaf=title;
        if(leaf.StartsWith("g-p-",StringComparison.OrdinalIgnoreCase))leaf=I18n.T("ChatGPT 项目 ","ChatGPT project ")+leaf[^Math.Min(4,leaf.Length)..];
                    if(leaf.Length==0)leaf=path;
                    project=new("d:"+path,leaf);
                }
                shared[path]=project;
            }
            f.Project=project;
        }
    }
    string Label(Guid id)
    {
        if(names.TryGetValue(id,out string? name)&&!string.IsNullOrWhiteSpace(name)&&name!="Guardian review")return name;
        string kind=name=="Guardian review"?I18n.T("未关联的后台审核","Unlinked review"):I18n.T("未命名对话","Untitled conversation");
        return $"{kind} · {id.ToString("N")[^6..]}";
    }
    void ReadNames()
    {
        try
        {
            using var stream=new FileStream(Path.Combine(home,"session_index.jsonl"),FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            using var reader=new StreamReader(stream);
            while(reader.ReadLine() is string line)
            {
                try
                {
                    using var doc=JsonDocument.Parse(line);
                    var el=doc.RootElement;
                    if(el.TryGetProperty("id",out var key) && key.TryGetGuid(out Guid id) &&
                        el.TryGetProperty("thread_name",out var name) && name.ValueKind==JsonValueKind.String)
                    {
                        string s=name.GetString()!.Replace('\r',' ').Replace('\n',' ').Trim();
                        if(s.Length>0 && s.Length<=150)names[id]=s;
                    }
                }
                catch(Exception e) when(e is JsonException or InvalidOperationException){}
            }
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){}
    }
    readonly byte[] head=new byte[196608];
    void ReadHeader(Guid id,FileInfo file)
    {
        try
        {
            using var stream=new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            int n=stream.Read(head);
            int end=head.AsSpan(0,n).IndexOf((byte)10);
            if(end<=0)return;
            using var doc=JsonDocument.Parse(head.AsMemory(0,end));
            var el=doc.RootElement.GetProperty("payload");
            if(!el.TryGetProperty("cwd",out var path))return;
            Guid parent=default;
            bool child=false;
            if(el.TryGetProperty("source",out var src)&&src.ValueKind==JsonValueKind.Object&&
                src.TryGetProperty("subagent",out var agent)&&agent.ValueKind==JsonValueKind.Object &&
                agent.TryGetProperty("thread_spawn",out var spawn)&&spawn.TryGetProperty("parent_thread_id",out var p))
                child=p.TryGetGuid(out parent);
            if(!child && (src.ValueKind==JsonValueKind.Object&&src.TryGetProperty("subagent",out _) ||
                el.TryGetProperty("agent_path",out var ap)&&ap.ValueKind==JsonValueKind.String) &&
                el.TryGetProperty("parent_thread_id",out var pp)&&pp.ValueKind==JsonValueKind.String)
                child=pp.TryGetGuid(out parent);
            AddThread(id,path.GetString()??"",parent,child);
            if(child && parent!=Guid.Empty)headerParents[id]=parent;
        }
        catch(Exception ex) when(ex is JsonException or InvalidOperationException or IOException or KeyNotFoundException or UnauthorizedAccessException){}
    }

    // Read only the project map and thread/directory metadata. Read-only URI, no lock or journal writes.
    [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)]
    static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string file,out IntPtr db,int flags,IntPtr vfs);
    [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)]
    static extern int sqlite3_prepare_v2(IntPtr db,[MarshalAs(UnmanagedType.LPUTF8Str)]string sql,int n,out IntPtr stmt,IntPtr tail);
    [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_step(IntPtr s);
    [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)] static extern IntPtr sqlite3_column_text(IntPtr s,int i);
    [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_finalize(IntPtr s);
    [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_close(IntPtr db);
    static string Col(IntPtr s,int i)=>Marshal.PtrToStringUTF8(sqlite3_column_text(s,i))??"";
    void ReadProjects()
    {
        var file=Path.Combine(home,"state_5.sqlite");
        if(!File.Exists(file))return;
        IntPtr db=IntPtr.Zero;
        try
        {
            if(sqlite3_open_v2(new Uri(file).AbsoluteUri+"?mode=ro&immutable=1",out db,65,IntPtr.Zero)!=0)return;
            void Read(string sql,Action<IntPtr> row)
            {
                if(sqlite3_prepare_v2(db,sql,-1,out var stmt,IntPtr.Zero)!=0)return;
                try{while(sqlite3_step(stmt)==100)row(stmt);}
                finally {sqlite3_finalize(stmt);}
            }
            roots.Clear();
            Read("SELECT r.path,p.id,p.name FROM project_roots r JOIN projects p ON p.id=r.project_id",s=>AddRoot(Col(s,0),Col(s,1),Col(s,2)));
            Read("SELECT t.id,t.cwd,e.parent_thread_id,t.agent_path,instr(t.source,'\"subagent\"'),t.name FROM threads t LEFT JOIN thread_spawn_edges e ON t.id=e.child_thread_id",s=>{
                if(!Guid.TryParse(Col(s,0),out Guid id))return;
                bool child=Guid.TryParse(Col(s,2),out var parent);
                string name=Col(s,5).Replace('\r',' ').Replace('\n',' ').Trim();
                AddThread(id,Col(s,1),parent,child||Col(s,3).Length>0||Col(s,4)!="0",name.Length is >0 and <=150?name:null);
            });
        }
        catch(Exception ex) when(ex is DllNotFoundException or EntryPointNotFoundException or UriFormatException){}
        finally{if(db!=IntPtr.Zero)sqlite3_close(db);}
    }
}
