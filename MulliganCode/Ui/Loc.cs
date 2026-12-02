using System.Collections.Generic;
using Godot;

namespace Mulligan.Ui;

/// <summary>
/// Strings, kept in code.
///
/// The mod ships no .pck, so there is no localisation table to register and no
/// Godot export step in the build. For a mod with a dozen strings that is a
/// straight win: the whole build is "compile one DLL".
///
/// Language follows the game's own setting via Godot's TranslationServer locale,
/// so a player on Chinese gets Chinese without configuring anything. Unknown
/// locales fall back to English.
/// </summary>
internal static class Loc
{
    private static readonly Dictionary<string, string> En = new()
    {
        ["mulligan.button.savescum"]    = "Save Scum",
        ["mulligan.button.mulligan"]    = "Mulligan",
        ["mulligan.tip.savescum"]       = "Retry this encounter exactly as it played out.",
        ["mulligan.tip.mulligan"]       = "Retry this encounter with the randomness re-rolled.",
        ["mulligan.tip.unavailable"]    = "Unavailable: {0}",
        ["mulligan.vote.title"]         = "Retry this encounter?",
        ["mulligan.vote.savescum"]      = "{0} wants to retry this encounter as it was.",
        ["mulligan.vote.mulligan"]      = "{0} wants to retry this encounter with the randomness re-rolled.",
        ["mulligan.vote.accept"]        = "Agree",
        ["mulligan.vote.decline"]       = "Decline",
        ["mulligan.vote.waiting"]       = "Waiting for the group: {0} of {1} agreed",
        ["mulligan.vote.countdown"]     = "{0}s",
        ["mulligan.vote.declined"]      = "Retry declined.",
        ["mulligan.vote.declinedby"]    = "Retry declined by {0}.",
        ["mulligan.vote.timedout"]      = "Nobody answered in time; carrying on.",
        ["mulligan.vote.aborted"]       = "Retry cancelled.",
        ["mulligan.vote.proposed"]      = "Asking the group...",
        ["mulligan.failed"]             = "Retry failed: {0}. Use Save and Quit, then Continue.",
        ["mulligan.step.leaving"]       = "Leaving the fight...",
        ["mulligan.step.loading"]       = "Loading the fight...",
        ["mulligan.step.reopening"]     = "Reopening the lobby...",
        ["mulligan.step.players"]       = "Waiting for players to rejoin ({0} of {1})",
        ["mulligan.step.host"]          = "Waiting for the host to reopen the lobby...",
        ["mulligan.step.joining"]       = "Joining the host...",
        ["mulligan.step.others"]        = "Waiting for the other players ({0} of {1})",
        ["mulligan.step.handsoff"]      = "Please do not press anything.",
        ["mulligan.step.countdown"]     = "Still working. Gives up in {0}s.",
        ["mulligan.failed.coop"]        = "Retry failed: {0}. From Multiplayer, the host picks Load and everyone else picks Join.",
        ["mulligan.attempt"]            = "Mulligan {0} for this encounter.",
        ["mulligan.player"]             = "Player {0}",
        ["mulligan.you"]                = "You",
    };

    private static readonly Dictionary<string, string> Zh = new()
    {
        ["mulligan.button.savescum"]    = "读档重来",
        ["mulligan.button.mulligan"]    = "重抽",
        ["mulligan.tip.savescum"]       = "以完全相同的随机结果重新开始这场战斗。",
        ["mulligan.tip.mulligan"]       = "重新随机后再开始这场战斗。",
        ["mulligan.tip.unavailable"]    = "不可用：{0}",
        ["mulligan.vote.title"]         = "重来这场战斗？",
        ["mulligan.vote.savescum"]      = "{0} 想以相同的随机结果重来这场战斗。",
        ["mulligan.vote.mulligan"]      = "{0} 想重新随机后重来这场战斗。",
        ["mulligan.vote.accept"]        = "同意",
        ["mulligan.vote.decline"]       = "拒绝",
        ["mulligan.vote.waiting"]       = "等待队友：已有 {0}/{1} 同意",
        ["mulligan.vote.countdown"]     = "{0} 秒",
        ["mulligan.vote.declined"]      = "重来被拒绝。",
        ["mulligan.vote.declinedby"]    = "{0} 拒绝了重来。",
        ["mulligan.vote.timedout"]      = "无人及时回应，继续游戏。",
        ["mulligan.vote.aborted"]       = "重来已取消。",
        ["mulligan.vote.proposed"]      = "正在询问队友……",
        ["mulligan.failed"]             = "重来失败：{0}。请使用“保存并退出”后再“继续”。",
        ["mulligan.step.leaving"]       = "正在离开战斗……",
        ["mulligan.step.loading"]       = "正在载入战斗……",
        ["mulligan.step.reopening"]     = "正在重新开放房间……",
        ["mulligan.step.players"]       = "等待玩家重新加入（{0}/{1}）",
        ["mulligan.step.host"]          = "等待房主重新开放房间……",
        ["mulligan.step.joining"]       = "正在加入房主……",
        ["mulligan.step.others"]        = "等待其他玩家（{0}/{1}）",
        ["mulligan.step.handsoff"]      = "请不要按任何键。",
        ["mulligan.step.countdown"]     = "仍在进行，{0} 秒后放弃。",
        ["mulligan.failed.coop"]        = "重来失败：{0}。请在多人游戏菜单中：房主选择读取，其他人选择加入。",
        ["mulligan.attempt"]            = "本场战斗的第 {0} 次重抽。",
        ["mulligan.player"]             = "玩家 {0}",
        ["mulligan.you"]                = "你",
    };

    private static Dictionary<string, string> Table
    {
        get
        {
            string locale;
            try { locale = TranslationServer.GetLocale() ?? "en"; }
            catch { locale = "en"; }

            return locale.StartsWith("zh") ? Zh : En;
        }
    }

    public static string T(string key)
    {
        if (Table.TryGetValue(key, out var s)) return s;
        if (En.TryGetValue(key, out var fallback)) return fallback;
        return key;
    }

    public static string T(string key, params object[] args)
    {
        var template = T(key);
        try { return string.Format(template, args); }
        catch { return template; }
    }
}
