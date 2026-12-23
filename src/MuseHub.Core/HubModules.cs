// Chưng cất DeepSeek Harness 23/12/2026: mọi tính năng Hub là module có manifest,
// profile theo ghế, vòng đời tự dọn. Không cài dsh, không nạp plugin bên thứ ba.
namespace MuseHub.Core;

/// <summary>Manifest module Hub: Id/ServiceKey ổn định, phụ thuộc và profile khai rõ.</summary>
public sealed record HubModuleManifest(string Id, string ServiceKey, string[] DependsOn, string[] Profiles);

/// <summary>Ngữ cảnh vòng đời module: đăng ký listener/timer/công cụ qua Track,
/// registry thu hồi ngược thứ tự khi dừng — gỡ module không để trạng thái sót.</summary>
public sealed class HubModuleContext
{
    private readonly List<IDisposable> _tracked = new();
    public int TrackedCount => _tracked.Count;
    public T Track<T>(T resource) where T : IDisposable { _tracked.Add(resource); return resource; }
    internal List<string> DisposeAll()
    {
        var errors = new List<string>();
        for (var i = _tracked.Count - 1; i >= 0; i--)
        {
            try { _tracked[i].Dispose(); }
            catch (Exception ex) { errors.Add(ex.Message); }
        }
        _tracked.Clear();
        return errors;
    }
}

public static class HubProfiles
{
    /// <summary>Bundle module theo ghế; khởi động tự kéo phụ thuộc (closure).</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Bundles =
        new Dictionary<string, string[]>
        {
            ["quan"] = new[] { "hall-tailnet", "task-board", "workflow-ben", "radar-quota", "approvals", "so-offline", "so-gate", "library", "station-profiles", "ai-local", "key-vault", "updater" },
            ["dich-truyen"] = new[] { "hall-tailnet", "task-board", "workflow-ben", "library" },
            ["build"] = new[] { "hall-tailnet", "task-board", "workflow-ben", "radar-quota", "approvals", "library" },
            ["ky"] = new[] { "hall-tailnet", "task-board", "workflow-ben", "library" },
            ["ai-local"] = new[] { "hall-tailnet", "task-board", "workflow-ben", "radar-quota", "so-offline", "so-gate", "ai-local", "key-vault" },
            ["so"] = new[] { "so-offline", "so-gate" },
        };
    public static bool IsValid(string? profile) => profile is not null && Bundles.ContainsKey(profile);
}

public static class HubModules
{
    /// <summary>Catalog module nội bộ nhà; thêm tính năng = thêm manifest ở đây.</summary>
    public static readonly HubModuleManifest[] Catalog =
    {
        new("core-shell", "hub:shell", new string[] { }, new[] { "quan", "dich-truyen", "build", "ky", "ai-local", "so" }),
        new("hall-tailnet", "hub:hall", new[] { "core-shell" }, new[] { "quan", "dich-truyen", "build", "ky", "ai-local" }),
        new("task-board", "hub:tasks", new[] { "core-shell" }, new[] { "quan", "dich-truyen", "build", "ky", "ai-local" }),
        new("workflow-ben", "hub:runs", new[] { "hall-tailnet", "task-board" }, new[] { "quan", "dich-truyen", "build", "ky", "ai-local" }),
        new("radar-quota", "hub:radar", new[] { "workflow-ben", "approvals" }, new[] { "quan", "build", "ai-local" }),
        new("approvals", "hub:approvals", new[] { "hall-tailnet" }, new[] { "quan", "build" }),
        new("so-offline", "hub:so", new[] { "core-shell" }, new[] { "quan", "ai-local", "so" }),
        new("so-gate", "hub:so-gate", new[] { "so-offline", "hall-tailnet" }, new[] { "quan", "ai-local", "so" }),
        new("library", "hub:library", new[] { "core-shell" }, new[] { "quan", "dich-truyen", "build", "ky" }),
        new("station-profiles", "hub:profiles", new[] { "core-shell" }, new[] { "quan" }),
        new("ai-local", "hub:ai-local", new[] { "hall-tailnet", "so-offline" }, new[] { "quan", "ai-local" }),
        new("key-vault", "hub:keys", new[] { "core-shell" }, new[] { "quan", "ai-local" }),
        new("updater", "hub:update", new[] { "core-shell" }, new[] { "quan" }),
    };

    /// <summary>Kiểm catalog: trùng id/serviceKey, thiếu phụ thuộc, vòng, profile lạ. Rỗng = đạt.</summary>
    public static List<string> Validate(IEnumerable<HubModuleManifest>? catalog = null)
    {
        var mods = (catalog ?? Catalog).ToList();
        var errors = new List<string>();
        foreach (var g in mods.GroupBy(m => m.Id).Where(g => g.Count() > 1))
            errors.Add($"trùng module {g.Key}");
        foreach (var g in mods.GroupBy(m => m.ServiceKey).Where(g => g.Count() > 1))
            errors.Add($"trùng serviceKey {g.Key}");
        var byId = mods.GroupBy(m => m.Id).ToDictionary(g => g.Key, g => g.First());
        foreach (var m in mods)
        {
            foreach (var d in m.DependsOn)
                if (!byId.ContainsKey(d)) errors.Add($"{m.Id} thiếu phụ thuộc {d}");
            foreach (var p in m.Profiles)
                if (!HubProfiles.IsValid(p)) errors.Add($"{m.Id} profile lạ {p}");
        }
        var state = new Dictionary<string, int>();
        void Visit(string id, List<string> stack)
        {
            state[id] = 1;
            foreach (var d in byId[id].DependsOn)
            {
                if (!byId.ContainsKey(d)) continue;
                if (state.GetValueOrDefault(d) == 1) errors.Add("vòng phụ thuộc " + string.Join("->", stack.Append(d)));
                else if (state.GetValueOrDefault(d) == 0) Visit(d, stack.Append(d).ToList());
            }
            state[id] = 2;
        }
        foreach (var m in mods)
            if (state.GetValueOrDefault(m.Id) == 0) Visit(m.Id, new() { m.Id });
        return errors;
    }

    /// <summary>Giải profile thành danh sách module theo thứ tự topo (phụ thuộc trước),
    /// tự kéo closure. Profile lạ/catalog lỗi trả danh sách rỗng kèm lỗi ở Validate.</summary>
    public static List<HubModuleManifest> ResolveProfile(string? profile, IEnumerable<HubModuleManifest>? catalog = null)
    {
        if (!HubProfiles.IsValid(profile) || Validate(catalog).Count > 0) return new();
        var byId = (catalog ?? Catalog).ToDictionary(m => m.Id);
        var wanted = new HashSet<string>();
        void Pull(string id)
        {
            if (!wanted.Add(id)) return;
            foreach (var d in byId[id].DependsOn) Pull(d);
        }
        foreach (var id in HubProfiles.Bundles[profile!])
            if (byId.ContainsKey(id)) Pull(id);
        var ordered = new List<HubModuleManifest>();
        var done = new HashSet<string>();
        void Emit(string id)
        {
            if (!done.Add(id)) return;
            foreach (var d in byId[id].DependsOn) Emit(d);
            ordered.Add(byId[id]);
        }
        foreach (var id in wanted) Emit(id);
        return ordered;
    }

    public static string Summary(string profile = "quan")
    {
        var errors = Validate();
        if (errors.Count > 0) return "catalog lỗi: " + string.Join("; ", errors);
        var mods = ResolveProfile(profile);
        return $"profile {profile}: {mods.Count} module ({string.Join(", ", mods.Select(m => m.Id))})";
    }
}

/// <summary>Registry vòng đời: start theo profile, stop ngược thứ tự + tự dọn Track.
/// Dịch vụ tra qua ServiceKey ổn định, chỉ khi module đang chạy.</summary>
public sealed class HubModuleRegistry
{
    private readonly Dictionary<string, (HubModuleManifest Manifest, Action<HubModuleContext> Start, Action? Stop)> _defs = new();
    private readonly Dictionary<string, HubModuleContext> _running = new();
    private readonly List<string> _startOrder = new();
    public IReadOnlyList<string> Running => _startOrder.ToList();

    public string? Register(HubModuleManifest manifest, Action<HubModuleContext> start, Action? stop = null)
    {
        if (_defs.ContainsKey(manifest.Id)) return $"trùng module {manifest.Id}";
        if (_defs.Values.Any(d => d.Manifest.ServiceKey == manifest.ServiceKey))
            return $"trùng serviceKey {manifest.ServiceKey}";
        _defs[manifest.Id] = (manifest, start, stop);
        return null;
    }

    /// <summary>Khởi động profile: module chưa đăng ký implementation thì bỏ qua có ghi nhận,
    /// module đã chạy không chạy lại. Trả danh sách đã khởi động lần này.</summary>
    public List<string> StartProfile(string profile, IEnumerable<HubModuleManifest>? catalog = null)
    {
        var started = new List<string>();
        foreach (var m in HubModules.ResolveProfile(profile, catalog))
        {
            if (_running.ContainsKey(m.Id) || !_defs.TryGetValue(m.Id, out var def)) continue;
            var ctx = new HubModuleContext();
            def.Start(ctx);
            _running[m.Id] = ctx;
            _startOrder.Add(m.Id);
            started.Add(m.Id);
        }
        return started;
    }

    /// <summary>Dừng một module: thu hồi Track ngược thứ tự rồi gọi stop. false = chưa chạy.</summary>
    public bool Stop(string id)
    {
        if (!_running.TryGetValue(id, out var ctx)) return false;
        ctx.DisposeAll();
        _defs[id].Stop?.Invoke();
        _running.Remove(id);
        _startOrder.Remove(id);
        return true;
    }

    public int StopAll()
    {
        var n = 0;
        for (var i = _startOrder.Count - 1; i >= 0; i--)
            if (Stop(_startOrder[i])) n++;
        return n;
    }

    /// <summary>Tra dịch vụ qua khóa ổn định; module dừng/chưa chạy thì null.</summary>
    public string? ResolveService(string serviceKey)
    {
        var def = _defs.Values.FirstOrDefault(d => d.Manifest.ServiceKey == serviceKey);
        return def.Manifest is not null && _running.ContainsKey(def.Manifest.Id) ? def.Manifest.Id : null;
    }
}
