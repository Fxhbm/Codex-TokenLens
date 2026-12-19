using System.IO;
using System.Text.Json;
using System.Diagnostics;

namespace TokenLens;

// Timestamps, counts and a weekly quota sample only. Never persist message content.
internal readonly record struct Sample(long At, long Tokens, long Cached, long Reset, double Used);
internal sealed class Session
{
    public ProjectRef Project=new("unknown",I18n.T("未归类","Unassigned"));
    public Guid ConversationId=Guid.NewGuid();
    public string ConversationName=I18n.T("未命名对话","Untitled conversation");
    public long Size, Modified, Offset, Total, Cached, Context, Capacity, ContextTime;
    public int Bad;
    public bool IsAgent;
    public readonly List<Sample> Points = new();
    static long Number(JsonElement e, string name) => e.ValueKind==JsonValueKind.Object &&
        e.TryGetProperty(name, out var n) && n.ValueKind==JsonValueKind.Number && n.TryGetInt64(out long v) ? v : 0;
    static JsonElement Get(JsonElement e, string name) => e.ValueKind==JsonValueKind.Object &&
        e.TryGetProperty(name,out var v) ? v : default;
    public void Parse(ReadOnlyMemory<byte> line)
    {
        var prefix = line.Span[..Math.Min(line.Length,220)];
        if (prefix.IndexOf("\"session_meta\""u8)>=0 && Points.Count==0)
        {
            IsAgent = line.Span.IndexOf("\"subagent\""u8)>=0 || line.Span.IndexOf("\"agent_path\":\""u8)>=0;
            return;
        }
        if (prefix.IndexOf("\"token_count\""u8)<0 || prefix.IndexOf("\"event_msg\""u8)<0) return;
        try
        {
            using var doc=JsonDocument.Parse(line);
            var root=doc.RootElement;
            var payload=Get(root,"payload");
            if (Get(root,"type").GetString()!="event_msg" || Get(payload,"type").GetString()!="token_count") return;
            long at=Get(root,"timestamp").GetDateTimeOffset().ToUnixTimeMilliseconds();
            var rate=Get(payload,"rate_limits");
            var id=Get(rate,"limit_id");
            long reset=0;
            double used=-1;
            if (id.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null || id.GetString()=="codex")
            {
                var weekly=Get(rate,"primary");
                if (Number(weekly,"window_minutes")!=10080) weekly=Get(rate,"secondary");
                var pct=Get(weekly,"used_percent");
                if (Number(weekly,"window_minutes")==10080 && pct.ValueKind==JsonValueKind.Number &&
                    pct.TryGetDouble(out double value) && value>=0 && value<=100 && Number(weekly,"resets_at")>0)
                {
                    reset=Number(weekly,"resets_at")*1000;
                    used=value;
                }
            }
            var info=Get(payload,"info");
            var total=Get(info,"total_token_usage");
            var last=Get(info,"last_token_usage");
            long next=Number(total,"total_tokens"), cache=Number(total,"cached_input_tokens");
            long current=Number(last,"total_tokens"), capacity=Number(info,"model_context_window");
            long delta=0, hit=0;
            // On a fork the first cumulative count can include the parent's entire history.
            if (next>0 && next!=Total)
            {
                if (Total>0 && next>Total) { delta=next-Total; hit=cache-Cached; }
                else { delta=current>0 ? Math.Min(current,next) : 0; hit=Number(last,"cached_input_tokens"); }
                Total=next;
                Cached=cache;
                if (current>0 && capacity>0) { Context=current; Capacity=capacity; ContextTime=at; }
            }
            if (delta>0 || reset>0) Points.Add(new(at,delta,Math.Clamp(hit,0,delta),reset,used));
        }
        catch (Exception e) when(e is JsonException or InvalidOperationException or FormatException) { Bad++; }
    }

    // A message can contain megabytes of image data. Only buffer short event lines.
    public void Append(Stream s, bool compressed, long length, byte[] block, byte[] scratch)
    {
        int held=0;
        bool longLine=false;
        long position=compressed ? 0 : Offset;
        void Feed(byte[] data,int n)
        {
            int i=0;
            while (i<n)
            {
                int count=data.AsSpan(i,n-i).IndexOf((byte)10);
                bool complete=count>=0;
                if (!complete) count=n-i;
                if (held+count>scratch.Length) longLine=true;
                if (!longLine)
                {
                    if (held==0 && complete) Parse(data.AsMemory(i,count));
                    else
                    {
                        data.AsSpan(i,count).CopyTo(scratch.AsSpan(held));
                        held+=count;
                        if (complete) Parse(scratch.AsMemory(0,held));
                    }
                }
                i+=count+(complete?1:0);
                if (complete) { held=0; longLine=false; Offset=position+i; }
            }
            position+=n;
        }
        if (compressed) { Zstd.Read(s,Feed); if(held>0 && !longLine)Parse(scratch.AsMemory(0,held)); }
        else
        {
            s.Position=Offset;
            while(position<length)
            {
                int n=s.Read(block,0,(int)Math.Min(block.Length,length-position));
                if(n==0) throw new EndOfStreamException();
                Feed(block,n);
            }
        }
    }
}

// The binary cache stores no paths, prompts, account IDs or credentials.
internal sealed class Meter
{
    readonly Projects projects;
    readonly string home,cache;
    readonly byte[] block=new byte[512*1024], scratch=new byte[256*1024];
    Dictionary<Guid,Session> sessions=new();
    const int Version=0x544c5304;
    bool dirty;
    long lastSave;
    public Meter(string codexHome, string folder)
    {
        home=codexHome;
        projects=new Projects(home);
        cache=Path.Combine(folder,"counter.bin");
        try
        {
            using var r=new BinaryReader(File.Open(cache,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete));
            if(r.ReadInt32()!=Version) return;
            int n=r.ReadInt32();
            for(int i=0;i<n;i++)
            {
                var id=new Guid(r.ReadBytes(16));
                var f=new Session{Size=r.ReadInt64(),Modified=r.ReadInt64(),Offset=r.ReadInt64(),
                    Total=r.ReadInt64(),Cached=r.ReadInt64(),Context=r.ReadInt64(),Capacity=r.ReadInt64(),
                    ContextTime=r.ReadInt64(),Bad=r.ReadInt32(),IsAgent=r.ReadBoolean()};
                int pts=r.ReadInt32();
                for(int j=0;j<pts;j++) f.Points.Add(new(r.ReadInt64(),r.ReadInt64(),r.ReadInt64(),r.ReadInt64(),r.ReadDouble()));
                sessions[id]=f;
            }
        }
        catch { sessions.Clear(); }
    }
    public void Save()
    {
        if(!dirty) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
            string temp=cache+"."+Environment.ProcessId+".tmp";
            using(var w=new BinaryWriter(File.Create(temp)))
            {
                w.Write(Version);w.Write(sessions.Count);
                foreach(var (id,s) in sessions)
                {
                    w.Write(id.ToByteArray());w.Write(s.Size);w.Write(s.Modified);w.Write(s.Offset);
                    w.Write(s.Total);w.Write(s.Cached);w.Write(s.Context);w.Write(s.Capacity);w.Write(s.ContextTime);
                    w.Write(s.Bad);w.Write(s.IsAgent);w.Write(s.Points.Count);
                    foreach(var v in s.Points){w.Write(v.At);w.Write(v.Tokens);w.Write(v.Cached);w.Write(v.Reset);w.Write(v.Used);}
                }
            }
            File.Move(temp,cache,true);
            lastSave=Environment.TickCount64;
            dirty=false;
        }
        catch (Exception e) when(e is IOException or UnauthorizedAccessException) { }
    }

    static Guid Key(FileInfo f)
    {
        var name=f.Name.AsSpan();
        int length=name.Length-(name.EndsWith(".zst")?10:6);
        return length>=36 && Guid.TryParse(name[(length-36)..length],out Guid id) ? id : Guid.Empty;
    }
    public Report Read(Action<Report>? partial=null)
    {
        var found=new Dictionary<Guid,FileInfo>();
        int errors=0;
        foreach (var dir in new[]{"sessions","archived_sessions"})
        {
            var path=new DirectoryInfo(Path.Combine(home,dir));
            if (!path.Exists){ if (dir=="sessions") errors++; continue; }
            try
            {
                foreach(var file in path.EnumerateFiles("rollout-*.jsonl*",new EnumerationOptions{RecurseSubdirectories=true,AttributesToSkip=FileAttributes.ReparsePoint}))
                {
                    if(!file.Name.EndsWith(".jsonl")&&!file.Name.EndsWith(".jsonl.zst"))continue;
                    var key=Key(file);
                    if(key==Guid.Empty){errors++;continue;}
                    if(!found.TryGetValue(key,out var other)||other.Extension==".zst")found[key]=file;
                }
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException) {errors++;}
        }
        var next=new Dictionary<Guid,Session>();
        bool posted=false;
        var timer=Stopwatch.StartNew();
        foreach(var (key,file) in found.OrderBy(v=>v.Value.Extension==".zst").ThenByDescending(v=>v.Value.LastWriteTimeUtc))
        {
            bool packed=file.Extension==".zst";
            if(packed && partial!=null && (!posted || timer.ElapsedMilliseconds>4000))
            {
                posted=true;timer.Restart();
                partial(Calculate(next,errors,found.Count-next.Count));
            }
            sessions.TryGetValue(key,out var state);
            try
            {
                long bytes=file.Length, modified=file.LastWriteTimeUtc.Ticks;
                if (state==null || state.Size!=(packed?-bytes:bytes) || state.Modified!=modified)
                {
                    if(packed && !Zstd.Available){errors++;continue;}
                    if(state==null || packed || state.Size<0 || state.Size>=bytes)state=new();
                    using var stream=new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete,4096,FileOptions.SequentialScan);
                    state.Append(stream,packed,bytes,block,scratch);
                    state.Modified=modified;
                    state.Size=packed?-bytes:bytes;
                    dirty=true;
                }
                next[key]=state;
                if(state.Bad>0)errors++;
            }
            catch (Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                errors++;
                if(sessions.TryGetValue(key,out var saved))next[key]=saved;
            }
        }
        if(found.Count==0 && sessions.Count>0 && errors>0)throw new IOException(I18n.T("日志目录不可用","Log directory unavailable"));
        if(sessions.Count!=next.Count)dirty=true;
        sessions=next;
        projects.Bind(sessions,found);
        if(Environment.TickCount64-lastSave>90000||lastSave==0)Save();
        return Calculate(sessions,errors,0);
    }
    static Report Calculate(Dictionary<Guid,Session> files, int errors, int pending)
        => Report.Build(files.Values, DateTimeOffset.Now,errors,pending);
}
