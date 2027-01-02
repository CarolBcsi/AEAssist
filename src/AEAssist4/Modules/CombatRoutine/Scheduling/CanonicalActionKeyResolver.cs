using System.Globalization;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine;

/// <summary>
/// 零分配两级规范动作键解析器：在 <c>InstallPublication</c> 时一次性建立目录主/替换/反向确认映射，
/// 稳态热路径按 Tier 1 预建字典 → Tier 2 <c>ActionStates.Span</c> 扫描（优先精确 <c>CanonicalId</c>）→ 64 槽有界未录目录缓存归一，
/// 彻底消除 <c>"host.manual.*"</c> / <c>"host.custom-hotkey.*"</c> 假键。
/// </summary>
internal sealed class CanonicalActionKeyResolver
{
    private const int UncatalogedCacheCapacity = 64;

    private readonly Dictionary<uint, ActionCatalogKey> _primaryById = new();
    private readonly Dictionary<uint, ActionCatalogKey> _secondaryById = new();
    private readonly Dictionary<uint, ActionCatalogEntry> _entryById = new();
    private readonly Dictionary<uint, ActionCatalogKey> _uncatalogedCache = new(UncatalogedCacheCapacity);
    private ActionCatalogKey _potionKey;
    private ActionCatalog _catalog = ActionCatalog.Empty;

    /// <summary>安装新循环发布时重建 Tier 1 映射并清空未入目录缓存。</summary>
    public void Install(ActionCatalog catalog)
    {
        Clear();
        _catalog = catalog;
        var entries = catalog.Entries;
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (entry.Kind == ActionKind.Potion && string.IsNullOrEmpty(_potionKey.Value))
                _potionKey = entry.Key;

            if (entry.CanonicalId != 0u)
            {
                _primaryById.TryAdd(entry.CanonicalId, entry.Key);
                _entryById.TryAdd(entry.CanonicalId, entry);
                RegisterReverseConfirmationAliases(entry);
            }

            if (entry.AoeReplacementId != 0u)
            {
                _secondaryById.TryAdd(entry.AoeReplacementId, entry.Key);
                _entryById.TryAdd(entry.AoeReplacementId, entry);
            }

            if (entry.AreaDamageReplacementId != 0u)
            {
                _secondaryById.TryAdd(entry.AreaDamageReplacementId, entry.Key);
                _entryById.TryAdd(entry.AreaDamageReplacementId, entry);
            }
        }
    }

    /// <summary>卸载循环发布时清空全部索引与缓存。</summary>
    public void Clear()
    {
        _primaryById.Clear();
        _secondaryById.Clear();
        _entryById.Clear();
        _uncatalogedCache.Clear();
        _potionKey = default;
        _catalog = ActionCatalog.Empty;
    }

    /// <summary>
    /// 将实际动作 ID（及可选基础槽位动作 ID）归一化为当前循环目录的真实 <see cref="ActionCatalogKey"/>；
    /// 未入目录动作命中容量 64 的稳定缓存键（稳态零分配）。
    /// </summary>
    public ActionCatalogKey Resolve(in CombatFrame frame, uint actualId, uint baseActionId = 0u, bool isItemOrPotion = false)
    {
        if (actualId == 0u && baseActionId == 0u)
            return default;

        // Tier 1：预建目录字典（优先精确 CanonicalId，再查基础槽位 ID，再查替换与反向确认映射）。
        if (actualId != 0u && _primaryById.TryGetValue(actualId, out var primary))
            return primary;
        if (baseActionId != 0u && baseActionId != actualId && _primaryById.TryGetValue(baseActionId, out var basePrimary))
            return basePrimary;
        if (actualId != 0u && _secondaryById.TryGetValue(actualId, out var secondary))
            return secondary;
        if (baseActionId != 0u && baseActionId != actualId && _secondaryById.TryGetValue(baseActionId, out var baseSecondary))
            return baseSecondary;

        // Tier 2：零分配扫描当帧 ActionStates.Span（优先精确 CanonicalId，其次 RequiresReplacementResolution/Potion 替换 ID）。
        var states = frame.ActionStates.Span;
        if (states.Length > 0)
        {
            if (actualId != 0u)
            {
                for (var i = 0; i < states.Length; i++)
                {
                    if (states[i].CanonicalId == actualId)
                        return states[i].ActionKey;
                }
            }

            if (baseActionId != 0u && baseActionId != actualId)
            {
                for (var i = 0; i < states.Length; i++)
                {
                    if (states[i].CanonicalId == baseActionId)
                        return states[i].ActionKey;
                }
            }

            ActionCatalogKey fallbackResolved = default;
            for (var i = 0; i < states.Length; i++)
            {
                ref readonly var st = ref states[i];
                if (st.ResolvedId != actualId || actualId == 0u)
                    continue;
                if (_catalog.TryGetEntry(st.ActionKey, out var entry)
                    && (entry.RequiresReplacementResolution || entry.Kind is ActionKind.Potion or ActionKind.Item))
                {
                    return st.ActionKey;
                }
                if (string.IsNullOrEmpty(fallbackResolved.Value))
                    fallbackResolved = st.ActionKey;
            }

            if (!string.IsNullOrEmpty(fallbackResolved.Value))
                return fallbackResolved;
        }

        if (isItemOrPotion && !string.IsNullOrEmpty(_potionKey.Value))
            return _potionKey;

        // 未入目录兜底：容量 64 有界缓存稳定键（如疾跑、未入目录职能技、未入目录药水）。
        var cacheId = actualId != 0u ? actualId : baseActionId;
        if (_uncatalogedCache.TryGetValue(cacheId, out var cached))
            return cached;

        var key = isItemOrPotion
            ? new ActionCatalogKey(FrameworkHostCommands.Potion)
            : new ActionCatalogKey(string.Create(CultureInfo.InvariantCulture, $"uncataloged.{cacheId}"));
        if (_uncatalogedCache.Count < UncatalogedCacheCapacity)
            _uncatalogedCache[cacheId] = key;
        return key;
    }

    /// <summary>按已归一化键或动作 ID 推断动作车道（GCD / oGCD）；未知时由调用方回退默认。</summary>
    public bool TryResolveLane(in CombatFrame frame, ActionCatalogKey key, uint actualId, out ActionLane lane, out ActionKind kind)
    {
        if (!string.IsNullOrEmpty(key.Value) && _catalog.TryGetEntry(key, out var entry))
        {
            kind = entry.Kind;
            lane = entry.Kind == ActionKind.Gcd ? ActionLane.Gcd : ActionLane.Ogcd;
            return true;
        }

        if (actualId != 0u && _entryById.TryGetValue(actualId, out var byId))
        {
            kind = byId.Kind;
            lane = byId.Kind == ActionKind.Gcd ? ActionLane.Gcd : ActionLane.Ogcd;
            return true;
        }

        var states = frame.ActionStates.Span;
        for (var i = 0; i < states.Length; i++)
        {
            ref readonly var st = ref states[i];
            if ((actualId != 0u && (st.CanonicalId == actualId || st.ResolvedId == actualId))
                || (!string.IsNullOrEmpty(key.Value) && st.ActionKey == key))
            {
                if (_catalog.TryGetEntry(st.ActionKey, out var stateEntry))
                {
                    kind = stateEntry.Kind;
                    lane = stateEntry.Kind == ActionKind.Gcd ? ActionLane.Gcd : ActionLane.Ogcd;
                    return true;
                }
            }
        }

        lane = ActionLane.Ogcd;
        kind = ActionKind.Ogcd;
        return false;
    }

    private void RegisterReverseConfirmationAliases(in ActionCatalogEntry entry)
    {
        switch (entry.CanonicalId)
        {
            // 舞者标准舞步结束 -> 单人/双人变体
            case 16003u:
                _secondaryById.TryAdd(16191u, entry.Key);
                _secondaryById.TryAdd(16192u, entry.Key);
                _entryById.TryAdd(16191u, entry);
                _entryById.TryAdd(16192u, entry);
                break;
            // 舞者技巧舞步结束 -> 单/双/三/四人变体
            case 16004u:
                _secondaryById.TryAdd(16193u, entry.Key);
                _secondaryById.TryAdd(16194u, entry.Key);
                _secondaryById.TryAdd(16195u, entry.Key);
                _secondaryById.TryAdd(16196u, entry.Key);
                _entryById.TryAdd(16193u, entry);
                _entryById.TryAdd(16194u, entry);
                _entryById.TryAdd(16195u, entry);
                _entryById.TryAdd(16196u, entry);
                break;
            // 忍者结印/忍术失误 -> 通灵之术·兔（2272）
            case 2260u or 2265u or 2266u or 2267u or 2268u or 2269u or 2270u or 2271u or 16491u or 16492u
                or 18873u or 18874u or 18875u or 18876u or 18877u or 18878u or 18879u or 18880u or 18881u:
                _secondaryById.TryAdd(2272u, entry.Key);
                _entryById.TryAdd(2272u, entry);
                break;
        }
    }
}
