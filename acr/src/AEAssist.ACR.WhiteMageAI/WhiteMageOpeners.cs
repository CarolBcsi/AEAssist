using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.WhiteMage.WhiteMageActions;

namespace AEAssist.ACR.WhiteMageAI;

/// <summary>白魔法师 v4 倒计时起手方案声明（标准短倒计时动态预读闪耀/飞石，0s 直接进循环）。</summary>
internal static class WhiteMageOpeners
{
    /// <summary>白魔法师内置起手方案列表。</summary>
    public static readonly OpenerProgram[] All =
    [
        CommonOpenerBuilder.StandardShortPrecastOpener(
            "standard",
            "ai.whm.opener.standard",
            in Filler,
            target: OpenerTargetSpec.CurrentTarget,
            isDefault: true),
    ];
}
