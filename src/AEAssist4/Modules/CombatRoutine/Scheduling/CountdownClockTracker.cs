using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine;

/// <summary>
/// 统一倒计时时钟追踪器：以墙钟投影准确区分倒计时自然归零、手动取消、无空帧重启与提前抢开，
/// 统一产出 <see cref="EncounterSnapshot"/> 的倒计时生命周期字段与 <c>PullWindowOpen</c>，
/// 替代旧 <c>PullWindowTracker</c> 与各子系统独立倒计时探测。
/// </summary>
internal sealed class CountdownClockTracker
{
    /// <summary>单帧倒计时剩余时间上跳超过此阈值（毫秒）即判定为重开。</summary>
    internal const long RestartJumpThresholdMs = 500L;

    /// <summary>倒计时消失时，墙钟投影剩余时间不大于此阈值（毫秒）才可视为自然归零。</summary>
    internal const long NaturalZeroProjectedMaxMs = 150L;

    /// <summary>倒计时消失时，上一帧剩余时间不大于此阈值（毫秒）才可视为自然归零。</summary>
    internal const long NaturalZeroPrevMaxMs = 1_000L;

    /// <summary>自然归零后开放开怪窗口的持续时长（毫秒）。</summary>
    internal const long PullWindowDurationMs = 3_000L;

    private long? _prevCountdownMs;
    private long _prevSampledAtMs;
    private long _generation;
    private long? _initialMs;
    private long _pullWindowUntilMs;
    private CountdownLifecycleState _state = CountdownLifecycleState.Inactive;
    private long _lastObservedUpdateSeq = long.MinValue;
    private long _lastObservedAtMs = long.MinValue;
    private long? _lastObservedRawCountdown;
    private bool _lastObservedInCombat;
    private bool _lastObservedTargetInCombat;
    private bool _cancelledPendingReengage;

    /// <summary>当前倒计时生命周期状态。</summary>
    public CountdownLifecycleState State => _state;

    /// <summary>倒计时被手动取消后是否暂缓主动开怪，直至重新进入战斗、发起新倒计时或切换场景/会话。</summary>
    public bool SuppressProactiveAttackAfterCancel => _cancelledPendingReengage;

    /// <summary>当前倒计时单调代次（首次启动或每次重开递增）。</summary>
    public long Generation => _generation;

    /// <summary>当前倒计时启动/重开时观测到的初始长度（毫秒）；未激活时为 null。</summary>
    public long? InitialMs => _initialMs;

    /// <summary>开怪窗口在指定时刻剩余的毫秒数（0 表示未开放）。</summary>
    public long RemainingPullWindowMs(long nowMs) =>
        _pullWindowUntilMs > nowMs ? _pullWindowUntilMs - nowMs : 0L;

    /// <summary>开怪窗口在指定时刻是否开放。</summary>
    public bool IsPullWindowOpen(long nowMs) => nowMs < _pullWindowUntilMs;

    /// <summary>
    /// 观测当前帧并向 <paramref name="frame"/> 的 <see cref="EncounterSnapshot"/> 写入统一倒计时字段。
    /// 同一 Update 内重复调用保持幂等，不重复推进代次或改写状态。
    /// </summary>
    public void Observe(ref CombatFrame frame)
    {
        var nowMs = frame.Header.SampledAtMs;
        var updateSeq = FrameworkUpdateScope.Current?.Sequence ?? long.MinValue;
        var rawCountdown = frame.Encounter.CountdownRemainingMs;
        var inCombat = frame.Encounter.InCombat == true;
        var targetInCombat = FrameQuery.IsCurrentTargetInCombat(in frame);

        // 同一帧（相同 Update 序号与相同采样时间戳且关键输入未变）幂等回填，避免服务预检与调度器双次推进。
        if (updateSeq != long.MinValue
            && updateSeq == _lastObservedUpdateSeq
            && nowMs == _lastObservedAtMs
            && rawCountdown == _lastObservedRawCountdown
            && inCombat == _lastObservedInCombat
            && targetInCombat == _lastObservedTargetInCombat)
        {
            frame = ApplySnapshot(in frame, nowMs);
            return;
        }

        _lastObservedUpdateSeq = updateSeq;
        _lastObservedAtMs = nowMs;
        _lastObservedRawCountdown = rawCountdown;
        _lastObservedInCombat = inCombat;
        _lastObservedTargetInCombat = targetInCombat;

        var engaged = inCombat || targetInCombat;
        if (engaged)
            _cancelledPendingReengage = false;

        if (rawCountdown is { } remaining && remaining >= 0)
        {
            _cancelledPendingReengage = false;
            if (!_prevCountdownMs.HasValue)
            {
                _generation++;
                _initialMs = remaining;
                _pullWindowUntilMs = 0L;
                _state = engaged && remaining > 0
                    ? CountdownLifecycleState.EarlyPulled
                    : remaining == 0
                        ? OpenNaturalZero(nowMs)
                        : CountdownLifecycleState.Active;
            }
            else if (remaining > _prevCountdownMs.Value + RestartJumpThresholdMs)
            {
                // 无空帧重启：递增代次、刷新初始时长、清掉旧开怪窗。
                _generation++;
                _initialMs = remaining;
                _pullWindowUntilMs = 0L;
                _state = engaged && remaining > 0
                    ? CountdownLifecycleState.EarlyPulled
                    : CountdownLifecycleState.Restarted;
            }
            else if (engaged && remaining > 0)
            {
                _pullWindowUntilMs = 0L;
                _state = CountdownLifecycleState.EarlyPulled;
            }
            else if (remaining == 0)
            {
                if (_state != CountdownLifecycleState.NaturalZero)
                    _state = OpenNaturalZero(nowMs);
            }
            else
            {
                _state = CountdownLifecycleState.Active;
            }

            _prevCountdownMs = remaining;
            _prevSampledAtMs = nowMs;
        }
        else
        {
            if (_prevCountdownMs is { } prevMs)
            {
                var elapsedMs = Math.Max(0L, nowMs - _prevSampledAtMs);
                var expectedRemaining = prevMs - elapsedMs;
                if (_state == CountdownLifecycleState.EarlyPulled)
                {
                    // 已判定提前抢开后倒计时消失：不开启 PullWindow，进战中保持 EarlyPulled 一帧后归于 Inactive。
                    _pullWindowUntilMs = 0L;
                    _state = engaged ? CountdownLifecycleState.EarlyPulled : CountdownLifecycleState.Inactive;
                }
                else if (_state == CountdownLifecycleState.NaturalZero)
                {
                    // 已在 0ms 打开过自然归零窗：绝不因倒计时消失二次续期；过期或进战即关闭。
                    if (!engaged && nowMs < _pullWindowUntilMs)
                    {
                        _state = CountdownLifecycleState.NaturalZero;
                    }
                    else
                    {
                        _pullWindowUntilMs = 0L;
                        _state = CountdownLifecycleState.Inactive;
                        _initialMs = null;
                    }
                }
                else if (expectedRemaining <= NaturalZeroProjectedMaxMs && prevMs <= NaturalZeroPrevMaxMs)
                {
                    // 墙钟投影确认自然归零（兼容 400ms 掉帧），开启 3000ms PullWindowOpen。
                    _state = OpenNaturalZero(nowMs);
                }
                else if (engaged)
                {
                    // 倒计时消失同帧检测到已进战（此前剩余 > 150ms 或 > 1000ms）：判定提前抢开。
                    _pullWindowUntilMs = 0L;
                    _state = CountdownLifecycleState.EarlyPulled;
                }
                else
                {
                    // 手动取消：严禁开启 PullWindowOpen，并锁存主动开怪抑制直到真正进战或新倒计时启动。
                    _pullWindowUntilMs = 0L;
                    _state = CountdownLifecycleState.Cancelled;
                    _cancelledPendingReengage = true;
                }

                _prevCountdownMs = null;
                _prevSampledAtMs = nowMs;
            }
            else
            {
                if (engaged)
                {
                    // 已进战后关闭过渡拉怪窗（战斗状态本身即保持战斗相关）。
                    _pullWindowUntilMs = 0L;
                    _state = CountdownLifecycleState.Inactive;
                }
                else if (nowMs < _pullWindowUntilMs)
                {
                    _state = CountdownLifecycleState.NaturalZero;
                }
                else
                {
                    _pullWindowUntilMs = 0L;
                    _state = CountdownLifecycleState.Inactive;
                    _initialMs = null;
                }
            }
        }

        frame = ApplySnapshot(in frame, nowMs);
    }

    /// <summary>清空倒计时状态与开怪窗口（换图、换职业、卸载发布时调用）。</summary>
    public void Reset()
    {
        _prevCountdownMs = null;
        _prevSampledAtMs = 0L;
        _initialMs = null;
        _pullWindowUntilMs = 0L;
        _state = CountdownLifecycleState.Inactive;
        _lastObservedUpdateSeq = long.MinValue;
        _lastObservedAtMs = long.MinValue;
        _lastObservedRawCountdown = null;
        _lastObservedInCombat = false;
        _lastObservedTargetInCombat = false;
        _cancelledPendingReengage = false;
    }

    private CountdownLifecycleState OpenNaturalZero(long nowMs)
    {
        _pullWindowUntilMs = nowMs + PullWindowDurationMs;
        return CountdownLifecycleState.NaturalZero;
    }

    private CombatFrame ApplySnapshot(in CombatFrame frame, long nowMs)
    {
        var pullOpen = IsPullWindowOpen(nowMs);
        var enc = frame.Encounter;
        if (enc.CountdownState == _state
            && enc.CountdownGeneration == _generation
            && enc.CountdownInitialMs == _initialMs
            && enc.PullWindowOpen == pullOpen)
        {
            return frame;
        }

        return frame with
        {
            Encounter = enc with
            {
                CountdownState = _state,
                CountdownGeneration = _generation,
                CountdownInitialMs = _initialMs,
                PullWindowOpen = pullOpen,
            }
        };
    }
}
