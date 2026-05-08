using Dalamud.Utility.Numerics;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.Graphics.Vfx;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Common.Lua;
using KodakkuAssist.Data;
using KodakkuAssist.Extensions;
using KodakkuAssist.Module.Draw;
using KodakkuAssist.Module.Draw.Manager;
using KodakkuAssist.Module.GameEvent;
using KodakkuAssist.Module.GameEvent.Struct;
using KodakkuAssist.Module.GameEvent.Types;
using KodakkuAssist.Module.GameOperate;
using KodakkuAssist.Script;
using Lumina.Data;
using Lumina.Excel.Sheets;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Net.Http;
using System.Numerics;
using System.Runtime.Intrinsics.Arm;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Windows.Forms.VisualStyles;
using System.Xml.Linq;
using KodaMarkType = KodakkuAssist.Module.GameOperate.MarkType;

namespace 肥猫的孕育产房;

[ScriptType(name: Name, territorys: [1345], guid: "5f365ada-2833-4164-92b3-8d11b7275b80",
    version: Version, author: "feimao", note: NoteStr, updateInfo: UpdateStr)]

/// <summary>
/// 脚本：<see cref="Name"/> 的主类实现。
/// 该脚本用于在 FFXIV 副本 "the Clyteum" 中提供战斗事件检测、文本/语音通知与地图绘制辅助。
/// - 包含若干 ScriptMethod 标注的事件响应（StartCasting、ActionEffect、NpcYell 等）
/// - 使用 DrawHelper / DrawTools 系列函数绘制范围、扇形、矩形等提示
/// - 暴露用户设置（TTS、绘图透明度等）供脚本框架读取
/// 说明：本文件仅添加注释，不修改原有逻辑。
/// </summary>
public class the_Clyteum
{
    const string NoteStr =
    """
    v0.0.0.1
    ----- 请在使用前阅读注意事项 以及根据情况修改用户设置 -----
    1. 如果需要某个机制的绘画或者哪里出了问题请在dc@我或者私信我
    2. 英文翻译将在后续更新中添加（什么时候XIV 文本检索更新了我就更，懒得查表了）
    3. 小怪部分和一些细节部分后续版本更新
    鸭门
    ----------------------------------
    ----- Please read the notes before use and adjust user settings as needed. -----
    1. If you need a draw or notice any issues, @ me on DC or DM me.
    2. English version will be added in the future update, I'll update it when XIV strings comp is updated.
    3. Mobs and some details will be added in future updates.
    Duckmen.
    """;

    const string UpdateStr =
    """
    v0.0.0.1
    鸭门
    ----------------------------------
    Duckmen.
    """;

    private const string Name = "LV.100 军工要地克吕提俄斯魔导工厂 [feimao.学习版]";
    private const string Version = "0.0.0.1";
    private const string DebugVersion = "a";

    private const bool Debugging = false;


    [UserSetting("播报语言(language)")]
    public Language language { get; set; } = Language.Chinese;

    [UserSetting("绘图不透明度，数值越大越显眼(Draw opacity — higher value = more visible)")]
    public static float ColorAlpha { get; set; } = 1f;

    [UserSetting("文字横幅提示开关(Banner text toggle)")]
    public bool isText { get; set; } = true;

    [UserSetting("TTS开关(TTS toggle)")]
    public bool isTTS { get; set; } = true;

    [UserSetting("EdgeTTS开关(EdgeTTS toggle)")]
    public bool isEdgeTTS { get; set; } = true;

    [UserSetting("是否自动使用防击退(Auto anti-knockback)")]
    public bool useAntiKnockBack { get; set; } = false;

    //[UserSetting("指路开关(Guide arrow toggle)")]
    //public bool isLead { get; set; } = true;

    //[UserSetting("目标标记开关(Target Marker toggle)")]
    //public bool isMark { get; set; } = true;

    //[UserSetting("本地目标标记开关(打开则为本地开关，关闭则为小队) - Local target marker toggle (ON = local only, OFF = party shared)")]
    //public bool LocalMark { get; set; } = true;

    [UserSetting("Debug开关, 非开发用请关闭 - Debug on/off (don't touch unless you know what you're doing)")]
    public bool isDebug { get; set; } = false;

    public enum Language
    {
        Chinese,
        English
    }


    private readonly object CountLock = new object();


    public void DebugMsg(string str, ScriptAccessory sa)
    {
        /// <summary>
        /// 辅助调试输出函数。
        /// 当 <see cref="isDebug"/> 为 true 时，将消息以 Debug 等级记录到脚本日志。
        /// 用于在开发/调试时快速打印内部状态或变量。
        /// </summary>
        if (!isDebug) return;
        sa.Log.Debug($"[DEBUG] {str}");
    }

    private ScriptAccessory _sa = null;

    public void Init(ScriptAccessory sa)
    {
        /// <summary>
        /// 脚本初始化入口。由脚本框架调用并传入 <see cref="ScriptAccessory"/> 实例。
        /// 主要职责：
        /// - 记录初始化日志
        /// - 清除已有绘图（防止重复叠加）
        /// - 保存 <paramref name="sa"/> 引用供内部使用
        /// - 异步检查脚本版本并在需要时通知用户
        /// - 清除框架中对本脚本的旧 UpdateAction 并刷新参数
        /// </summary>
        sa.Log.Debug($"脚本 {Name} v{Version}{DebugVersion} 完成初始化.");
        // 清空现有绘图，避免重载时残留
        sa.Method.RemoveDraw(".*");

        _sa = sa;

        // 异步检查版本（不阻塞主线程）
        _ = ScriptVersionChecker.CheckVersionAsync(
            sa,
            "5f365ada-2833-4164-92b3-8d11b7275b80",
            Version,
            showNotification: true
        );

        // 清理框架中可能残留的更新注册
        sa.Method.ClearFrameworkUpdateAction(this);

        // 初始化或重载该脚本使用的参数
        RefreshParams();
    }

    private void RefreshParams()
    {

    }

    #region Mobs
    [ScriptMethod(name: "---- 小怪-Mobs ----", eventType: EventTypeEnum.NpcYell, eventCondition: ["HelloayaWorld:asdf"],
        userControl: true)]
    /// <summary>
    /// 小怪处理入口（用于放置小怪相关事件的响应）。
    /// 框架在匹配到对应 <see cref="ScriptMethodAttribute"/> 时会调用此函数。
    /// 参数：
    /// - ev: 事件信息，包含 SourceId/TargetId/位置/原始字段等
    /// - sa: 脚本运行时辅助对象，提供绘图、日志与游戏 API
    /// </summary>
    public void mobs(Event ev, ScriptAccessory sa)
    {
    }

    [ScriptMethod(name: "伤头&插言 打断销毁", eventType: EventTypeEnum.ActionEffect, eventCondition: ["ActionId:regex:^75(38|51)$"], userControl: false)]
    /// <summary>
    /// 响应指定的 ActionEffect（例如某些技能打断或销毁效果），用于清除与目标相关的绘图提示。
    /// </summary>
    public void destoryCancelAction(Event ev, ScriptAccessory sa)
    {
        sa.Method.RemoveDraw($".*{ev.TargetId}");
    }

    [ScriptMethod(name: "坚实岩牢 - ", eventType: EventTypeEnum.StartCasting, eventCondition: ["ActionId:48962"])]
    /// <summary>
    /// 坚实岩牢 开始施法响应：在目标位置绘制一个圆形范围表示技能落点。
    /// 依赖 DrawHelper 绘制助手，默认使用危险色。
    /// </summary>
    public void Jianshiyanlao(Event ev, ScriptAccessory sa)
    {
        DrawHelper.DrawCircle(sa, ev.EffectPosition, new Vector2(5.9f), 3700, $"坚实岩牢-{ev.SourceId}", color: sa.Data.DefaultDangerColor);
    }

    [ScriptMethod(name: "坚实岩牢 Clear", eventType: EventTypeEnum.CancelAction, eventCondition: ["ActionId:48962"], userControl: false)]
    /// <summary>
    /// 坚实岩牢 取消/完成时清除对应绘图。
    /// </summary>
    public void JianshiyanlaoClear(Event ev, ScriptAccessory sa)
    {
        sa.Method.RemoveDraw($"坚实岩牢-{ev.SourceId}");
    }

    [ScriptMethod(name: "毒波 - ", eventType: EventTypeEnum.StartCasting, eventCondition: ["ActionId:49184"])]
    /// <summary>
    /// 毒波：在施法者前方绘制扇形区域表示技能范围。
    /// </summary>
    public void Dubo(Event ev, ScriptAccessory sa)
    {
        DrawHelper.DrawFanObject(sa, ev.SourceId, 0, new Vector2(7f), 120, 3700, $"毒波-{ev.SourceId}", sa.Data.DefaultDangerColor);
    }

    [ScriptMethod(name: "毒波 Clear", eventType: EventTypeEnum.CancelAction, eventCondition: ["ActionId:49184"], userControl: false)]
    /// <summary>
    /// 毒波结束时清除对应绘图。
    /// </summary>
    public void DuboClear(Event ev, ScriptAccessory sa)
    {
        sa.Method.RemoveDraw($"毒波-{ev.SourceId}");
    }
    #endregion


    #region Boss1
    [ScriptMethod(name: "---- Boss1 ----", eventType: EventTypeEnum.NpcYell, eventCondition: ["HelloayaWorld:asdf"],
        userControl: true)]
    /// <summary>
    /// Boss1 区块入口，保留用于分组设置与手动触发。
    /// </summary>
    public void Boss1(Event ev, ScriptAccessory sa)
    {
    }

    [ScriptMethod(name: "凶眼注目 - ", eventType: EventTypeEnum.StartCasting, eventCondition: ["ActionId:48896"])]
    /// <summary>
    /// Boss1 AOE 提示：当检测到技能开始施放，向队伍显示文字与 TTS 提示（AOE）。
    /// </summary>
    public void Boss1AOE(Event ev, ScriptAccessory sa)
    {
        string msg = language == Language.Chinese ? "AOE" : "AOE";
        if (isText) sa.Method.TextInfo($"{msg}", duration: 4700, true);
        sa.TTS($"{msg}", isEdgeTTS);
    }


    [ScriptMethod(name: "石化光束 - ", eventType: EventTypeEnum.StartCasting, eventCondition: ["ActionId:regex:^5017[78]$"])]
    /// <summary>
    /// 石化光束：绘制一条从施法者发出的长扇形光束（通常为范围/直线攻击）。
    /// </summary>
    public void Boss1Beam(Event ev, ScriptAccessory sa)
    {
        // 在施法者位置绘制扇形范围提示（DrawTypeEnum.Fan）——参数说明：
        // DrawHelper.DrawFanObject(
        //   sa               : ScriptAccessory，脚本运行时辅助对象，提供绘图与游戏数据接口
        //   owner            : ev.SourceId (ulong/uint) —— 绘图的基准对象（以该实体位置和朝向为中心绘制）
        //   rotation         : 0 —— 额外旋转（radian），相对于 owner 面朝方向的偏移；0 表示不偏移
        //   scale            : new Vector2(70f) —— 绘图缩��(宽, 长)，此处等同于半径或长度为 70 单位（通常为 (70,70)）
        //   angle            : 100 —— 扇形张角（度），此处表示 100° 开角（两侧各 50°）
        //   duration         : 8500 —— 持续时间（毫秒），绘图将在此时间后自动销毁（8.5 秒）
        //   name             : $"Buffet-{ev.SourceId}" —— 绘图标识名称，用于后续通过名称移除或替换
        //   color            : new Vector4(0,1,1,3) —— 颜色向量 (R,G,B,A)，此处为青色，alpha 为 3（引擎可能对 >1 的 alpha 有特殊处理）
        //   scaleByTime      : false —— 是否随时间扩展（动画），false 表示尺寸固定
        // )
        DrawHelper.DrawFanObject(sa, ev.SourceId, 0, new Vector2(70f), 100, 8500, $"Buffet-{ev.SourceId}", color: sa.Data.DefaultSafeColor, scaleByTime: false);
    }

    [ScriptMethod(name: "质量导弹 - ", eventType: EventTypeEnum.StartCasting, eventCondition: ["ActionId:48901"])]
    /// <summary>
    /// 质量导弹：显示分摊提示（文本 + TTS）并在目标位置绘制安全圈。
    /// </summary>
    public void Boss1Stack(Event ev, ScriptAccessory sa)
    {
        string tname = ev["TargetName"]?.ToString() ?? "未知目标";

        string msg = language == Language.Chinese ? $"与{tname}分摊" : $"Stack with {tname}";

        if (isText) sa.Method.TextInfo($"{msg}", duration: 4700, true);

        sa.TTS($"{msg}", isEdgeTTS);

        DrawHelper.DrawCircleObject(sa, ev.TargetId, new Vector2(6f), 4700, $"Boss1Stack-{ev.SourceId}", color: sa.Data.DefaultSafeColor, scaleByTime: false);
    }

    [ScriptMethod(name: "对地导弹 - ", eventType: EventTypeEnum.StartCasting, eventCondition: ["ActionId:48898"])]
    /// <summary>
    /// 对地导弹：在目标点绘制红色圆形表示落点危险区域。
    /// </summary>
    public void Duididaodan(Event ev, ScriptAccessory sa)
    {
        DrawHelper.DrawCircle(sa, ev.EffectPosition, new Vector2(5f), 2700, $"Duididaodan-{ev.SourceId}", color: new Vector4(1, 0, 0, ColorAlpha));
    }

    [ScriptMethod(name: "动态扫描仪 - ", eventType: EventTypeEnum.StartCasting, eventCondition: ["ActionId:48893"])]
    /// <summary>
    /// 动态扫描仪：提示玩家在被扫描时不要移动（文本 + TTS）。
    /// </summary>
    public void Dongtaisaomiaoyi(Event ev, ScriptAccessory sa)
    {
        string msg = language == Language.Chinese ? "即将被扫描时不要动" : "Don't move when about to be scanned";
        if (isText) sa.Method.TextInfo($"{msg}", duration: 5000, true);
        sa.TTS($"{msg}", isEdgeTTS);
    }
    #endregion


    #region Boss2
    [ScriptMethod(name: "---- Boss2 ----", eventType: EventTypeEnum.NpcYell, eventCondition: ["HelloayaWorld:asdf"],
        userControl: true)]
    /// <summary>
    /// Boss2 区块入口，保留用于分组设置与手动触发。
    /// </summary>
    public void Boss2(Event ev, ScriptAccessory sa)
    {
    }

    [ScriptMethod(name: "暗黑冲击 - ", eventType: EventTypeEnum.StartCasting, eventCondition: ["ActionId:48884"])]
    /// <summary>
    /// Boss2 AOE 提示：向队伍提示 AOE 即将到来（文本 + TTS）。
    /// </summary>
    public void Boss2AOE(Event ev, ScriptAccessory sa)
    {
        string msg = language == Language.Chinese ? "AOE" : "AOE";
        if (isText) sa.Method.TextInfo($"{msg}", duration: 4700, true);
        sa.TTS($"{msg}", isEdgeTTS);
    }

    

    [ScriptMethod(name: "肉弹 - ", eventType: EventTypeEnum.StartCasting, eventCondition: ["ActionId:regex:^48871$"])]
    /// <summary>
    /// 肉弹：在施法者前方绘制矩形警戒区域（危险色）。
    /// </summary>
    public void Boss2Roudan(Event ev, ScriptAccessory sa)
    {
        DrawHelper.DrawRectObjectNoTarget(sa, ev.SourceId, new Vector2(16, 40f), 4700, $"48871-{ev.SourceId}", sa.Data.DefaultDangerColor);
    }

    [ScriptMethod(name: "肉弹2 - ", eventType: EventTypeEnum.StartCasting, eventCondition: ["ActionId:regex:^50400|48876$"])]
    /// <summary>
    /// 肉弹2：与肉弹类似，但持续时间更短。
    /// </summary>
    public void Boss2Roudan2(Event ev, ScriptAccessory sa)
    {
        DrawHelper.DrawRectObjectNoTarget(sa, ev.SourceId, new Vector2(16, 40f), 2500, $"50400-48876-{ev.SourceId}", sa.Data.DefaultDangerColor);
    }

    [ScriptMethod(name: "肉压杀 - ", eventType: EventTypeEnum.StartCasting, eventCondition: ["ActionId:regex:^48878$"])]
    /// <summary>
    /// 肉压杀：提示击退相关的技能（文本、TTS、绘图），并可根据设置尝试自动使用防击退技能。
    /// </summary>
    public void Boss2Rouyasha(Event ev, ScriptAccessory sa)
    {
        string msg = language == Language.Chinese ? "注意击退" : "Be care of Knockback";
        if (isText) sa.Method.TextInfo($"{msg}", duration: 2800, true);
        if (isTTS) sa.Method.EdgeTTS($"{msg}");

        var dp = sa.Data.GetDefaultDrawProperties();
        dp.Name = "肉压杀";
        dp.Color = sa.Data.DefaultSafeColor;
        dp.Owner = sa.Data.Me;
        dp.TargetPosition = ev.SourcePosition;
        dp.Rotation = float.Pi;
        dp.Scale = new Vector2(2, 8);
        dp.DestoryAt = 2800;
        sa.Method.SendDraw(DrawModeEnum.Imgui, DrawTypeEnum.Displacement, dp);

        if (useAntiKnockBack)
        {
            sa.Method.UseAction(sa.Data.Me, 7559);
            sa.Method.UseAction(sa.Data.Me, 7548);
        }
    }

    [ScriptMethod(name: "呕吐 - ", eventType: EventTypeEnum.StartCasting, eventCondition: ["ActionId:regex:^50361$"])]
    /// <summary>
    /// 呕吐：在施法者面前绘制扇形范围表示危险区域。
    /// </summary>
    public void Boss2Outu(Event ev, ScriptAccessory sa)
    {
        DrawHelper.DrawFanObject(sa, ev.SourceId, 0, new Vector2(50f), 120, 4700, $"Outu-{ev.SourceId}", sa.Data.DefaultDangerColor, scaleByTime: false);
    }

    [ScriptMethod(name: "黑暗喷流 - ", eventType: EventTypeEnum.StartCasting, eventCondition: ["ActionId:regex:^48885$"])]
    /// <summary>
    /// 黑暗喷流：若当前玩家为目标，则提示分散（Spread）。
    /// </summary>
    public void Boss2Heianbenliu(Event ev, ScriptAccessory sa)
    {
        if (ev.TargetId == sa.Data.Me) 
        {
            string msg = language == Language.Chinese ? "分散" : "Spread";
            if (isText) sa.Method.TextInfo($"{msg}", duration: 3000, true);
            if (isTTS) sa.Method.EdgeTTS($"{msg}");
        }
    }

    [ScriptMethod(name: "黑暗重爆 - ", eventType: EventTypeEnum.StartCasting, eventCondition: ["ActionId:48887"])]
    /// <summary>
    /// 黑暗重爆：分摊技能提示（文本 + TTS）并绘制安全圈。
    /// </summary>
    public void Boss2Stack(Event ev, ScriptAccessory sa)
    {
        string tname = ev["TargetName"]?.ToString() ?? "未知目标";

        string msg = language == Language.Chinese ? $"与{tname}分摊" : $"Stack with {tname}";

        if (isText) sa.Method.TextInfo($"{msg}", duration: 4700, true);

        sa.TTS($"{msg}", isEdgeTTS);

        DrawHelper.DrawCircleObject(sa, ev.TargetId, new Vector2(6f), 4700, $"Boss1Stack-{ev.SourceId}", color: sa.Data.DefaultSafeColor, scaleByTime: false);
    }
    #endregion

    #region Boss3
    [ScriptMethod(name: "---- Boss3 ----", eventType: EventTypeEnum.NpcYell, eventCondition: ["HelloayaWorld:asdf"],
        userControl: true)]
    /// <summary>
    /// Boss3 区块入口，保留用于分组设置与手动触发。
    /// </summary>
    public void Boss3(Event ev, ScriptAccessory sa)
    {
    }


    [ScriptMethod(name: "废品处理 - ", eventType: EventTypeEnum.StartCasting, eventCondition: ["ActionId:48920"])]
    /// <summary>
    /// Boss3 AOE：提示全场范围攻击来袭（文本 + TTS）。
    /// </summary>
    public void Boss3AOE(Event ev, ScriptAccessory sa)
    {
        string msg = language == Language.Chinese ? "AOE" : "AOE";
        if (isText) sa.Method.TextInfo($"{msg}", duration: 4700, true);
        sa.TTS($"{msg}", isEdgeTTS);
    }

    [ScriptMethod(name: "虚无黑暗 - ", eventType: EventTypeEnum.StartCasting, eventCondition: ["ActionId:regex:^50313$"])]
    /// <summary>
    /// 虚无黑暗：在施法者前方绘制扇形范围（危险提示）。
    /// </summary>
    public void Boss3Xuwuheian(Event ev, ScriptAccessory sa)
    {
        DrawHelper.DrawFanObject(sa, ev.SourceId, 0, new Vector2(20f), 180, 4700, $"Xuwuheian-{ev.SourceId}", sa.Data.DefaultDangerColor, scaleByTime: false);
    }

    [ScriptMethod(name: "废料瘴气 - ", eventType: EventTypeEnum.StartCasting, eventCondition: ["ActionId:regex:^(48937|48943)$"])]
    /// <summary>
    /// 废料瘴气：根据事件持续时间绘制可变半径的扇形危险区域。
    /// </summary>
    public void Boss3Feiliaozhangqi(Event ev, ScriptAccessory sa)
    {
        int duration = int.TryParse(ev["DurationMilliseconds"]?.ToString(), out var d) ? d : 4700;

        DrawHelper.DrawFanObject(sa, ev.SourceId, 0, new Vector2(60f), 30, duration, $"Feiliaozhangqi-{ev.SourceId}-{duration}", color: new Vector4(1, 0, 0, ColorAlpha), scaleByTime: false);
    }

    [ScriptMethod(name: "废料光环 - ", eventType: EventTypeEnum.StartCasting, eventCondition: ["ActionId:regex:^(48935|48940)$"])]
    /// <summary>
    /// 废料光环：在指定位置绘制光环范围，颜色为危险色。
    /// </summary>
    public void Feiliaoguanghuan(Event ev, ScriptAccessory sa)
    {
        int duration = int.TryParse(ev["DurationMilliseconds"]?.ToString(), out var d) ? d : 6500;
        DrawHelper.DrawCircle(sa, ev.EffectPosition, new Vector2(7f), duration, $"Feiliaoguanghuan-{ev.SourceId}-{duration}", color: new Vector4(1, 0, 0, ColorAlpha), scaleByTime: false);
    }

    [ScriptMethod(name: "贪食之线 - ", eventType: EventTypeEnum.StartCasting, eventCondition: ["ActionId:48930"])]
    /// <summary>
    /// 贪食之线：分摊提示（文本 + TTS）并绘制分摊圈。
    /// </summary>
    public void Boss3Stack(Event ev, ScriptAccessory sa)
    {
        string tname = ev["TargetName"]?.ToString() ?? "未知目标";

        string msg = language == Language.Chinese ? $"与{tname}分摊" : $"Stack with {tname}";

        if (isText) sa.Method.TextInfo($"{msg}", duration: 4700, true);

        sa.TTS($"{msg}", isEdgeTTS);

        DrawHelper.DrawCircleObject(sa, ev.TargetId, new Vector2(6f), 4700, $"Boss1Stack-{ev.SourceId}", color: sa.Data.DefaultSafeColor, scaleByTime: false);
    }

    [ScriptMethod(name: "影戏 - ", eventType: EventTypeEnum.StartCasting, eventCondition: ["ActionId:50314"])]
    /// <summary>
    /// 影戏：如果目标为己方，则提示范围死刑并建议远离人群；否则给出避免提示。
    /// </summary>
    public void Boss3TankBuster(Event ev, ScriptAccessory sa)
    {
        if (ev.TargetId == sa.Data.Me)
        {
            string msg = language == Language.Chinese ? "范围死刑，远离人群" : "AOE tankbuster — Stay away from party";
            if (isText) sa.Method.TextInfo($"{msg}", duration: 4700, true);
            if (isTTS) sa.TTS($"{msg}", isEdgeTTS);
        }
        else
        {
            string msg = language == Language.Chinese ? "远离范围死刑" : "Avoid AOE tankbuster";
            if (isText) sa.Method.TextInfo($"{msg}", duration: 4700, true);
            if (isTTS) sa.TTS($"{msg}", isEdgeTTS);
        }
    }

    [ScriptMethod(name: "愤怒之线 - ", eventType: EventTypeEnum.StartCasting, eventCondition: ["ActionId:regex:^48928$"])]
    /// <summary>
    /// 愤怒之线：若当前玩家为目标则提示分散（Spread）。
    /// </summary>
    public void Boss2Spread(Event ev, ScriptAccessory sa)
    {
        if (ev.TargetId == sa.Data.Me)
        {
            string msg = language == Language.Chinese ? "分散" : "Spread";
            if (isText) sa.Method.TextInfo($"{msg}", duration: 3000, true);
            if (isTTS) sa.Method.EdgeTTS($"{msg}");
        }
    }

    #endregion
}


#region 函数集
public static class EventExtensions
{
    /// <summary>
    /// 尝试将字符串形式的十六进制 ID（例如 "0x1A" 或 "1A"）解析为 <see cref="uint"/>。
    /// 如果输入为空或解析失败返回 false。
    /// </summary>
    private static bool ParseHexId(string? idStr, out uint id)
    {
        id = 0;
        if (string.IsNullOrEmpty(idStr)) return false;
        try
        {
            var idStr2 = idStr.Replace("0x", "");
            id = uint.Parse(idStr2, System.Globalization.NumberStyles.HexNumber);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// 从事件字段中读取十六进制形式的 Id 并返回 uint 值，解析失败则返回 0。
    /// </summary>
    public static uint Id0(this Event @event)
    {
        return ParseHexId(@event["Id"], out var id) ? id : 0;
    }

    /// <summary>
    /// 从事件字段中读取十六进制形式的 Index 并返回 uint 值，解析失败则返回 0。
    /// </summary>
    public static uint Index(this Event ev)
    {
        return ParseHexId(ev["Index"], out var index) ? index : 0;
    }

    /// <summary>
    /// 从事件字段中以 JSON 反序列化 DataId 字段为 uint。
    /// 注意：若字段为空或格式不正确会抛出异常。
    /// </summary>
    public static uint DataId(this Event ev)
    {
        return JsonConvert.DeserializeObject<uint>(ev["DataId"]);
    }
}


public static class IbcHelper
{
    public static IGameObject? GetById(this ScriptAccessory sa, ulong gameObjectId)
    {
        return sa.Data.Objects.SearchById(gameObjectId);
    }

    /// <summary>
    /// 根据游戏对象 ID (GameObjectId) 在当前对象列表中查找并返回对应的 IGameObject。
    /// 若未找到则返回 null。
    /// </summary>

    public static IGameObject? GetMe(this ScriptAccessory sa)
    {
        return sa.Data.Objects.LocalPlayer;
    }

    /// <summary>
    /// 返回本地玩家对应的 IGameObject（LocalPlayer）。
    /// </summary>

    public static IEnumerable<IGameObject?> GetByDataId(this ScriptAccessory sa, uint dataId)
    {
        return sa.Data.Objects.Where(x => x.DataId == dataId);
    }

    /// <summary>
    /// 通过 DataId（资源/模板 ID）查询所有匹配的游戏对象集合。
    /// 常用于查找同一类型的小怪或物件。
    /// </summary>

    public static string GetPlayerJob(this ScriptAccessory sa, IPlayerCharacter? playerObject, bool fullName = false)
    {
        if (playerObject == null) return "None";
        return fullName ? playerObject.ClassJob.Value.Name.ToString() : playerObject.ClassJob.Value.Abbreviation.ToString();
    }

    /// <summary>
    /// 获取玩家的职业名称或简称（如 MT/ST/H1 等），用于文本显示或日志。
    /// 若 <paramref name="playerObject"/> 为 null 返回 "None"。
    /// </summary>

    /// <summary>
    /// 获取玩家的职能
    /// Return: "Tank"(坦克) / "Healer"(治疗) / "Melee DPS"(近战) / "Ranged DPS"(远程) / "Unknown" / "None"
    /// </summary>
    public static string GetPlayerRole(this ScriptAccessory sa, IPlayerCharacter? playerObject)
    {
        if (playerObject == null) return "None";
        return playerObject.ClassJob.Value.Role switch
        {
            1 => "Tank",        // 坦克
            4 => "Healer",      // 治疗
            2 => "Melee DPS",   // 近战DPS
            3 => "Ranged DPS",  // 远程DPS
            _ => "Unknown"
        };
    }

    /// <summary>
    /// 将玩家的 Role 值转换为易读的角色字符串（Tank/Healer/Melee DPS/Ranged DPS）。
    /// 若 playerObject 为 null 返回 "None"。
    /// </summary>

    public static float GetStatusRemainingTime(this ScriptAccessory sa, IBattleChara? battleChara, uint statusId)
    {
        if (battleChara == null || !battleChara.IsValid()) return 0;
        unsafe
        {
            BattleChara* charaStruct = (BattleChara*)battleChara.Address;
            var statusIdx = charaStruct->GetStatusManager()->GetStatusIndex(statusId);
            return charaStruct->GetStatusManager()->GetRemainingTime(statusIdx);
        }
    }

    /// <summary>
    /// 读取指定战斗单位身上某个状态（buff/debuff）的剩余时间（秒）。
    /// 若单位无效或不含该状态则返回 0。
    /// </summary>

    public static bool HasStatus(this ScriptAccessory sa, IBattleChara? battleChara, uint statusId)
    {
        if (battleChara == null || !battleChara.IsValid()) return false;
        unsafe
        {
            BattleChara* charaStruct = (BattleChara*)battleChara.Address;
            var statusIdx = charaStruct->GetStatusManager()->GetStatusIndex(statusId);
            return statusIdx != -1;
        }
    }

    /// <summary>
    /// 检查指定战斗单位是否存在某个状态（buff/debuff）。
    /// 返回 true 表示存在，false 表示不存在或单位无效。
    /// </summary>

    public static float GetHitboxRadius(IGameObject obj)
    {
        if (obj == null || !obj.IsValid()) return -1;
        return obj.HitboxRadius;
    }

    /// <summary>
    /// 获取对象的碰撞半径（Hitbox Radius）。对象无效时返回 -1。
    /// </summary>

    public static string GetObjectName(IGameObject obj)
    {
        if (obj == null || !obj.IsValid()) return "None";
        return obj.Name.ToString();
    }

    /// <summary>
    /// 获取对象的显示名称，若对象无效返回 "None"。
    /// </summary>

    /// <summary>
    /// 获取指定标记索引的对象EntityId
    /// </summary>
    public static unsafe ulong GetMarkerEntityId(uint markerIndex)
    {
        var markingController = MarkingController.Instance();
        if (markingController == null) return 0;
        if (markerIndex >= 17) return 0;

        return markingController->Markers[(int)markerIndex];
    }

    /// <summary>
    /// 通过标记索引（0-16）读取对应的实体 EntityId。
    /// 若标记系统不存在或索引越界则返回 0。
    /// </summary>

    /// <summary>
    /// 获取对象身上的标记
    /// </summary>
    /// <returns>MarkType</returns>
    public static MarkType GetObjectMarker(IGameObject? obj)
    {
        if (obj == null || !obj.IsValid()) return MarkType.None;

        ulong targetEntityId = obj.EntityId;

        for (uint i = 0; i < 17; i++)
        {
            var markerEntityId = GetMarkerEntityId(i);
            if (markerEntityId == targetEntityId)
            {
                return (MarkType)i;
            }
        }

        return MarkType.None;
    }

    /// <summary>
    /// 获取给定对象当前被分配的标记类型（如果有）。
    /// 返回 <see cref="MarkType.None"/> 表示未被标记。
    /// </summary>

    /// <summary>
    /// 检查对象是否有指定的标记
    /// </summary>
    public static bool HasMarker(IGameObject? obj, MarkType markType)
    {
        return GetObjectMarker(obj) == markType;
    }

    /// <summary>
    /// 判断对象是否被指定的标记类型标记。
    /// </summary>

    /// <summary>
    /// 检查对象是否有任何标记
    /// </summary>
    public static bool HasAnyMarker(IGameObject? obj)
    {
        return GetObjectMarker(obj) != MarkType.None;
    }

    /// <summary>
    /// 判断对象是否被任何标记标记。
    /// </summary>

    private static ulong GetMarkerForObject(IGameObject? obj)
    {
        if (obj == null) return 0;
        unsafe
        {
            for (uint i = 0; i < 17; i++)
            {
                var markerEntityId = GetMarkerEntityId(i);
                if (markerEntityId == obj.EntityId)
                {
                    return markerEntityId;
                }
            }
        }
        return 0;
    }

    private static MarkType GetMarkerTypeForObject(IGameObject? obj)
    {
        if (obj == null) return MarkType.None;
        unsafe
        {
            for (uint i = 0; i < 17; i++)
            {
                var markerEntityId = GetMarkerEntityId(i);
                if (markerEntityId == obj.EntityId)
                {
                    return (MarkType)i;
                }
            }
        }
        return MarkType.None;
    }

    /// <summary>
    /// 获取标记的名称
    /// </summary>
    public static string GetMarkerName(MarkType markType)
    {
        return markType switch
        {
            MarkType.Attack1 => "攻击1",
            MarkType.Attack2 => "攻击2",
            MarkType.Attack3 => "攻击3",
            MarkType.Attack4 => "攻击4",
            MarkType.Attack5 => "攻击5",
            MarkType.Bind1 => "止步1",
            MarkType.Bind2 => "止步2",
            MarkType.Bind3 => "止步3",
            MarkType.Ignore1 => "禁止1",
            MarkType.Ignore2 => "禁止2",
            MarkType.Square => "方块",
            MarkType.Circle => "圆圈",
            MarkType.Cross => "十字",
            MarkType.Triangle => "三角",
            MarkType.Attack6 => "攻击6",
            MarkType.Attack7 => "攻击7",
            MarkType.Attack8 => "攻击8",
            _ => "无标记"
        };
    }
}

public enum MarkType
{
    None = -1,
    Attack1 = 0,
    Attack2 = 1,
    Attack3 = 2,
    Attack4 = 3,
    Attack5 = 4,
    Bind1 = 5,
    Bind2 = 6,
    Bind3 = 7,
    Ignore1 = 8,
    Ignore2 = 9,
    Square = 10,
    Circle = 11,
    Cross = 12,
    Triangle = 13,
    Attack6 = 14,
    Attack7 = 15,
    Attack8 = 16,
    Count = 17
}

public static class ActionExt
{
    /// <summary>
    /// 检查指定动作是否已准备好并且可以对当前目标施放（包含目标相关的可施放状态检查）。
    /// 返回 true 表示可施放（Ready），false 表示冷却或不可用。
    /// </summary>
    public static unsafe bool IsReadyWithCanCast(uint actionId, ActionType actionType)
    {
        var am = ActionManager.Instance();
        if (am == null) return false;

        var adjustedId = am->GetAdjustedActionId(actionId);

        // 0 = Ready）
        if (am->GetActionStatus(actionType, adjustedId) != 0)
            return false;

        ulong targetId = 0;
        var ts = TargetSystem.Instance();
        if (ts != null && ts->GetTargetObject() != null)
            targetId = ts->GetTargetObject()->GetGameObjectId();

        return am->GetActionStatus(actionType, adjustedId, targetId) == 0;
    }

    public static bool IsSpellReady(this uint spellId) => IsReadyWithCanCast(spellId, ActionType.Action);
    public static bool IsAbilityReady(this uint abilityId) => IsReadyWithCanCast(abilityId, ActionType.EventAction);
}

#region 计算函数

public static class MathTools
{
    public static float DegToRad(this float deg) => (deg + 360f) % 360f / 180f * float.Pi;
    public static float RadToDeg(this float rad) => (rad + 2 * float.Pi) % (2 * float.Pi) / float.Pi * 180f;

    /// <summary>
    /// 将弧度值规范化到 -π 到 π 范围
    /// </summary>
    public static float NormalizeRadian(this float rad)
    {
        rad = (rad + 2 * float.Pi) % (2 * float.Pi); // 先转到 0-2π
        if (rad > float.Pi) rad -= 2 * float.Pi; // 如果大于 π，转到负数范围
        return rad;
    }

    /// <summary>
    /// 获得任意点与中心点的弧度值，以(0, 0, 1)方向为0，以(1, 0, 0)方向为pi/2。
    /// 即，逆时针方向增加。
    /// </summary>
    /// <param name="point">任意点</param>
    /// <param name="center">中心点</param>
    /// <returns></returns>
    public static float GetRadian(this Vector3 point, Vector3 center)
        => MathF.Atan2(point.X - center.X, point.Z - center.Z);

    /// <summary>
    /// 获得任意点与中心点的长度。
    /// </summary>
    /// <param name="point">任意点</param>
    /// <param name="center">中心点</param>
    /// <returns></returns>
    public static float GetLength(this Vector3 point, Vector3 center)
        => new Vector2(point.X - center.X, point.Z - center.Z).Length();

    /// <summary>
    /// 将任意点以中心点为圆心，逆时针旋转并延长。
    /// </summary>
    /// <param name="point">任意点</param>
    /// <param name="center">中心点</param>
    /// <param name="radian">旋转弧度</param>
    /// <param name="length">基于该点延伸长度</param>
    /// <returns></returns>
    public static Vector3 RotateAndExtend(this Vector3 point, Vector3 center, float radian, float length)
    {
        var baseRad = point.GetRadian(center);
        var baseLength = point.GetLength(center);
        var rotRad = baseRad + radian;
        return new Vector3(
            center.X + MathF.Sin(rotRad) * (length + baseLength),
            center.Y,
            center.Z + MathF.Cos(rotRad) * (length + baseLength)
        );
    }

    /// <summary>
    /// 获得某角度所在划分区域
    /// </summary>
    /// <param name="radian">输入弧度</param>
    /// <param name="regionNum">区域划分数量</param>
    /// <param name="baseRegionIdx">0度所在区域的初始Idx</param>>
    /// <param name="isDiagDiv">是否为斜分割，默认为false</param>
    /// <param name="isCw">是否顺时针增加，默认为false</param>
    /// <returns></returns>
    public static int RadianToRegion(this float radian, int regionNum, int baseRegionIdx = 0, bool isDiagDiv = false, bool isCw = false)
    {
        var sepRad = float.Pi * 2 / regionNum;
        var inputAngle = radian * (isCw ? -1 : 1) + (isDiagDiv ? sepRad / 2 : 0);
        var rad = (inputAngle + 4 * float.Pi) % (2 * float.Pi);
        return ((int)Math.Floor(rad / sepRad) + baseRegionIdx + regionNum) % regionNum;
    }

    /// <summary>
    /// 将输入点左右折叠
    /// </summary>
    /// <param name="point">待折叠点</param>
    /// <param name="centerX">中心折线坐标点</param>
    /// <returns></returns>
    public static Vector3 FoldPointHorizon(this Vector3 point, float centerX)
        => point with { X = 2 * centerX - point.X };

    /// <summary>
    /// 将输入点上下折叠
    /// </summary>
    /// <param name="point">待折叠点</param>
    /// <param name="centerZ">中心折线坐标点</param>
    /// <returns></returns>
    public static Vector3 FoldPointVertical(this Vector3 point, float centerZ)
        => point with { Z = 2 * centerZ - point.Z };

    /// <summary>
    /// 将输入点中心对称
    /// </summary>
    /// <param name="point">输入点</param>
    /// <param name="center">中心点</param>
    /// <returns></returns>
    public static Vector3 PointCenterSymmetry(this Vector3 point, Vector3 center)
        => point.RotateAndExtend(center, float.Pi, 0);

    /// <summary>
    /// 获取给定数的指定位数
    /// </summary>
    /// <param name="val">给定数值</param>
    /// <param name="x">对应位数，个位为1</param>
    /// <returns></returns>
    public static int GetDecimalDigit(this int val, int x)
    {
        var valStr = val.ToString();
        var length = valStr.Length;
        if (x < 1 || x > length) return -1;
        var digitChar = valStr[length - x]; // 从右往左取第x位
        return int.Parse(digitChar.ToString());
    }

    /// <summary>
    /// 根据角度和距离计算目标位置
    /// </summary>
    public static Vector3 GetPositionByAngle(Vector3 origin, float angleInDegrees, float distance)
    {
        float radian = angleInDegrees * MathF.PI / 180f;

        return new Vector3(
            origin.X + distance * MathF.Cos(radian),
            origin.Y,
            origin.Z + distance * MathF.Sin(radian)
        );
    }
}

#endregion 计算函数

#region 位置序列函数
public static class IndexHelper
{
    /// <summary>
    /// 输入玩家dataId，获得对应的位置index
    /// </summary>
    /// <param name="pid">玩家SourceId</param>
    /// <param name="sa"></param>
    /// <returns>该玩家对应的位置index</returns>
    public static int GetPlayerIdIndex(this ScriptAccessory sa, uint pid)
    {
        // 获得玩家 IDX
        return sa.Data.PartyList.IndexOf(pid);
    }

    /// <summary>
    /// 通过玩家的 SourceId(DataId) 在当前队伍列表中查找该玩家对应的位置索引。
    /// 用于将玩家标识映射到队伍中固定位置（0..n）。
    /// </summary>

    /// <summary>
    /// 获得主视角玩家对应的位置index
    /// </summary>
    /// <param name="sa"></param>
    /// <returns>主视角玩家对应的位置index</returns>
    public static int GetMyIndex(this ScriptAccessory sa)
    {
        return sa.Data.PartyList.IndexOf(sa.Data.Me);
    }

    /// <summary>
    /// 返回本地玩家在队伍列表中的索引位置。
    /// </summary>

    /// <summary>
    /// 输入玩家dataId，获得对应的位置称呼，输出字符仅作文字输出用
    /// </summary>
    /// <param name="pid">玩家SourceId</param>
    /// <param name="sa"></param>
    /// <returns>该玩家对应的位置称呼</returns>
    public static string GetPlayerJobById(this ScriptAccessory sa, uint pid)
    {
        // 获得玩家职能简称，无用处，仅作DEBUG输出
        var idx = sa.Data.PartyList.IndexOf(pid);
        var str = sa.GetPlayerJobByIndex(idx);
        return str;
    }

    /// <summary>
    /// 将玩家 Id 映射为在队伍中的位置称呼（例如 MT/ST/H1/H2/D1 等），仅用于显示/调试。
    /// </summary>

    /// <summary>
    /// 输入位置index，获得对应的位置称呼，输出字符仅作文字输出用
    /// </summary>
    /// <param name="idx">位置index</param>
    /// <param name="fourPeople">是否为四人迷宫</param>
    /// <param name="sa"></param>
    /// <returns></returns>
    public static string GetPlayerJobByIndex(this ScriptAccessory sa, int idx, bool fourPeople = false)
    {
        List<string> role8 = ["MT", "ST", "H1", "H2", "D1", "D2", "D3", "D4"];
        List<string> role4 = ["T", "H", "D1", "D2"];
        if (idx < 0 || idx >= 8 || (fourPeople && idx >= 4))
            return "Unknown";
        return fourPeople ? role4[idx] : role8[idx];
    }

    /// <summary>
    /// 将队伍索引映射为对应的位置称呼（8人或4人模式）。
    /// 返回值仅用于文本显示或日志。
    /// </summary>

    /// <summary>
    /// 将List内信息转换为字符串。
    /// </summary>
    /// <param name="sa"></param>
    /// <param name="myList"></param>
    /// <param name="isJob">是职业，在转为字符串前调用转职业函数</param>
    /// <typeparam name="T"></typeparam>
    /// <returns></returns>
    public static string BuildListStr<T>(this ScriptAccessory sa, List<T> myList, bool isJob = false)
    {
        return string.Join(", ", myList.Select(item =>
        {
            if (isJob && item != null && item is int i)
                return sa.GetPlayerJobByIndex(i);
            return item?.ToString() ?? "";
        }));
    }

    /// <summary>
    /// 将列表内容拼接为逗号分隔的字符串。若 isJob 为 true，视项为位置索引并转换为职位称呼。
    /// 泛型函数，适用于日志或显示队列信息。
    /// </summary>
}
#endregion 位置序列函数

#region 绘图函数

public static class DrawTools
{
    /// <summary>
    /// 返回绘图
    /// </summary>
    /// <param name="sa"></param>
    /// <param name="ownerObj">绘图基准，可为UID或位置</param>
    /// <param name="targetObj">绘图指向目标，可为UID或位置</param>
    /// <param name="delay">延时delay ms出现</param>
    /// <param name="destroy">绘图自出现起，经destroy ms消失</param>
    /// <param name="name">绘图名称</param>
    /// <param name="radian">绘制图形弧度范围</param>
    /// <param name="rotation">绘制图形旋转弧度，以owner面前为基准，逆时针增加</param>
    /// <param name="width">绘制图形宽度，部分图形可保持与长度一致</param>
    /// <param name="length">绘制图形长度，部分图形可保持与宽度一致</param>
    /// <param name="innerWidth">绘制图形内宽，部分图形可保持与长度一致</param>
    /// <param name="innerLength">绘制图形内长，部分图形可保持与宽度一致</param>
    /// <param name="drawModeEnum">绘图方式</param>
    /// <param name="drawTypeEnum">绘图类型</param>
    /// <param name="isSafe">是否使用安全色</param>
    /// <param name="byTime">动画效果随时间填充</param>
    /// <param name="byY">动画效果随距离变更</param>
    /// <param name="draw">是否直接绘图</param>
    /// <returns></returns>
    public static DrawPropertiesEdit DrawOwnerBase(this ScriptAccessory sa,
        object ownerObj, object targetObj, int delay, int destroy, string name,
        float radian, float rotation, float width, float length, float innerWidth, float innerLength,
        DrawModeEnum drawModeEnum, DrawTypeEnum drawTypeEnum, bool isSafe = false,
        bool byTime = false, bool byY = false, bool draw = true)
    {
        var dp = sa.Data.GetDefaultDrawProperties();
        dp.Name = name;
        dp.Scale = new Vector2(width, length);
        dp.InnerScale = new Vector2(innerWidth, innerLength);
        dp.Radian = radian;
        dp.Rotation = rotation;
        dp.Color = isSafe ? sa.Data.DefaultSafeColor : sa.Data.DefaultDangerColor;
        dp.Delay = delay;
        dp.DestoryAt = destroy;
        dp.ScaleMode |= byTime ? ScaleMode.ByTime : ScaleMode.None;
        dp.ScaleMode |= byY ? ScaleMode.YByDistance : ScaleMode.None;

        switch (ownerObj)
        {
            case uint u:
                dp.Owner = u;
                break;
            case ulong ul:
                dp.Owner = ul;
                break;
            case Vector3 spos:
                dp.Position = spos;
                break;
            default:
                throw new ArgumentException($"ownerObj {ownerObj} 的目标类型 {ownerObj.GetType()} 输入错误");
        }

        switch (targetObj)
        {
            case 0:
            case 0u:
                break;
            case uint u:
                dp.TargetObject = u;
                break;
            case ulong ul:
                dp.TargetObject = ul;
                break;
            case Vector3 tpos:
                dp.TargetPosition = tpos;
                break;
            default:
                throw new ArgumentException($"targetObj {targetObj} 的目标类型 {targetObj.GetType()} 输入错误");
        }

        if (draw)
            sa.Method.SendDraw(drawModeEnum, drawTypeEnum, dp);
        return dp;
    }

    /// <summary>
    /// DrawOwnerBase 为绘图操作提供基础构造器，接受 owner/target（ID 或 位置）、大小、旋转、颜色模式等参数。
    /// 调用者通常通过更高层的封装方法（如 DrawCircle/DrawFan/DrawRect 等）来生成特定类型的绘图。
    /// 返回构建好的 <see cref="DrawPropertiesEdit"/> 以便进一步修改（例如设置分组、解析模式等）。
    /// </summary>

    /// <summary>
    /// 返回指路绘图
    /// </summary>
    /// <param name="sa"></param>
    /// <param name="ownerObj">出发点</param>
    /// <param name="targetObj">结束点</param>
    /// <param name="delay">延时</param>
    /// <param name="destroy">消失时间</param>
    /// <param name="name">绘图名字</param>
    /// <param name="rotation">箭头旋转角度</param>
    /// <param name="width">箭头宽度</param>
    /// <param name="isSafe">是否安全色</param>
    /// <param name="draw">是否直接绘制</param>
    /// <returns></returns>
    public static DrawPropertiesEdit DrawGuidance(this ScriptAccessory sa,
        object ownerObj, object targetObj, int delay, int destroy, string name,
        float rotation = 0, float width = 1f, bool isSafe = true, bool draw = true)
        => sa.DrawOwnerBase(ownerObj, targetObj, delay, destroy, name, 0, rotation, width,
            width, 0, 0, DrawModeEnum.Imgui, DrawTypeEnum.Displacement, isSafe, false, true, draw);

    public static DrawPropertiesEdit DrawGuidance(this ScriptAccessory sa,
        object targetObj, int delay, int destroy, string name, float rotation = 0, float width = 1f, bool isSafe = true,
        bool draw = true)
        => sa.DrawGuidance((ulong)sa.Data.Me, targetObj, delay, destroy, name, rotation, width, isSafe, draw);

    /// <summary>
    /// 返回圆形绘图
    /// </summary>
    /// <param name="sa"></param>
    /// <param name="ownerObj">圆心</param>
    /// <param name="delay">延时</param>
    /// <param name="destroy">消失时间</param>
    /// <param name="name">绘图名字</param>
    /// <param name="scale">圆形径长</param>
    /// <param name="byTime">是否随时间扩充</param>
    /// <param name="isSafe">是否安全色</param>
    /// <param name="draw">是否直接绘制</param>
    /// <returns></returns>
    public static DrawPropertiesEdit DrawCircle(this ScriptAccessory sa,
        object ownerObj, int delay, int destroy, string name,
        float scale, bool isSafe = false, bool byTime = false, bool draw = true)
        => sa.DrawOwnerBase(ownerObj, 0, delay, destroy, name, 2 * float.Pi, 0, scale, scale,
            0, 0, DrawModeEnum.Default, DrawTypeEnum.Circle, isSafe, byTime, false, draw);

    /// <summary>
    /// 返回环形绘图
    /// </summary>
    /// <param name="sa"></param>
    /// <param name="ownerObj">圆心</param>
    /// <param name="delay">延时</param>
    /// <param name="destroy">消失时间</param>
    /// <param name="name">绘图名字</param>
    /// <param name="outScale">外径</param>
    /// <param name="innerScale">内径</param>
    /// <param name="byTime">是否随时间扩充</param>
    /// <param name="isSafe">是否安全色</param>
    /// <param name="draw">是否直接绘制</param>
    /// <returns></returns>
    public static DrawPropertiesEdit DrawDonut(this ScriptAccessory sa,
        object ownerObj, int delay, int destroy, string name,
        float outScale, float innerScale, bool isSafe = false, bool byTime = false, bool draw = true)
        => sa.DrawOwnerBase(ownerObj, 0, delay, destroy, name, 2 * float.Pi, 0, outScale, outScale, innerScale,
            innerScale, DrawModeEnum.Default, DrawTypeEnum.Donut, isSafe, byTime, false, draw);

    /// <summary>
    /// 返回扇形绘图
    /// </summary>
    /// <param name="sa"></param>
    /// <param name="ownerObj">圆心</param>
    /// <param name="targetObj">目标</param>
    /// <param name="delay">延时</param>
    /// <param name="destroy">消失时间</param>
    /// <param name="name">绘图名字</param>
    /// <param name="radian">弧度</param>
    /// <param name="rotation">旋转角度</param>
    /// <param name="outScale">外径</param>
    /// <param name="innerScale">内径</param>
    /// <param name="byTime">是否随时间扩充</param>
    /// <param name="isSafe">是否安全色</param>
    /// <param name="draw">是否直接绘制</param>
    /// <returns></returns>
    public static DrawPropertiesEdit DrawFan(this ScriptAccessory sa,
        object ownerObj, object targetObj, int delay, int destroy, string name, float radian, float rotation,
        float outScale, float innerScale, bool isSafe = false, bool byTime = false, bool draw = true)
        => sa.DrawOwnerBase(ownerObj, targetObj, delay, destroy, name, radian, rotation, outScale, outScale, innerScale,
            innerScale, DrawModeEnum.Default, DrawTypeEnum.Fan, isSafe, byTime, false, draw);

    public static DrawPropertiesEdit DrawFan(this ScriptAccessory sa,
        object ownerObj, int delay, int destroy, string name, float radian, float rotation,
        float outScale, float innerScale, bool isSafe = false, bool byTime = false, bool draw = true)
        => sa.DrawFan(ownerObj, 0, delay, destroy, name, radian, rotation, outScale, innerScale, isSafe, byTime, draw);

    /// <summary>
    /// 返回矩形绘图
    /// </summary>
    /// <param name="sa"></param>
    /// <param name="ownerObj">矩形起始</param>
    /// <param name="targetObj">目标</param>
    /// <param name="delay">延时</param>
    /// <param name="destroy">消失时间</param>
    /// <param name="name">绘图名字</param>
    /// <param name="rotation">旋转角度</param>
    /// <param name="width">矩形宽度</param>
    /// <param name="length">矩形长度</param>
    /// <param name="byTime">是否随时间扩充</param>
    /// <param name="byY">是否随距离扩充</param>
    /// <param name="isSafe">是否安全色</param>
    /// <param name="draw">是否直接绘制</param>
    /// <returns></returns>
    public static DrawPropertiesEdit DrawRect(this ScriptAccessory sa,
        object ownerObj, object targetObj, int delay, int destroy, string name, float rotation,
        float width, float length, bool isSafe = false, bool byTime = false, bool byY = false, bool draw = true)
        => sa.DrawOwnerBase(ownerObj, targetObj, delay, destroy, name, 0, rotation, width, length, 0, 0,
            DrawModeEnum.Default, DrawTypeEnum.Rect, isSafe, byTime, byY, draw);

    public static DrawPropertiesEdit DrawRect(this ScriptAccessory sa,
        object ownerObj, int delay, int destroy, string name, float rotation,
        float width, float length, bool isSafe = false, bool byTime = false, bool byY = false, bool draw = true)
        => sa.DrawRect(ownerObj, 0, delay, destroy, name, rotation, width, length, isSafe, byTime, byY, draw);

    /// <summary>
    /// 返回背对绘图
    /// </summary>
    /// <param name="sa"></param>
    /// <param name="targetObj">目标</param>
    /// <param name="delay">延时</param>
    /// <param name="destroy">消失时间</param>
    /// <param name="name">绘图名字</param>
    /// <param name="isSafe">是否安全色</param>
    /// <param name="draw">是否直接绘制</param>
    /// <returns></returns>
    public static DrawPropertiesEdit DrawSightAvoid(this ScriptAccessory sa,
        object targetObj, int delay, int destroy, string name, bool isSafe = true, bool draw = true)
        => sa.DrawOwnerBase(sa.Data.Me, targetObj, delay, destroy, name, 0, 0, 0, 0, 0, 0,
            DrawModeEnum.Default, DrawTypeEnum.SightAvoid, isSafe, false, false, draw);

    /// <summary>
    /// 返回击退绘图
    /// </summary>
    /// <param name="sa"></param>
    /// <param name="targetObj">击退源</param>
    /// <param name="delay">延时</param>
    /// <param name="destroy">消失时间</param>
    /// <param name="name">绘图名字</param>
    /// <param name="width">箭头宽</param>
    /// <param name="length">箭头长</param>
    /// <param name="isSafe">是否安全色</param>
    /// <param name="draw">是否直接绘制</param>
    /// <returns></returns>
    public static DrawPropertiesEdit DrawKnockBack(this ScriptAccessory sa,
        object targetObj, int delay, int destroy, string name, float width, float length,
        bool isSafe = false, bool draw = true)
        => sa.DrawOwnerBase(sa.Data.Me, targetObj, delay, destroy, name, 0, float.Pi, width, length, 0, 0,
            DrawModeEnum.Default, DrawTypeEnum.Displacement, isSafe, false, false, draw);

    /// <summary>
    /// 返回线型绘图
    /// </summary>
    /// <param name="sa"></param>
    /// <param name="ownerObj">线条起始</param>
    /// <param name="targetObj">线条目标</param>
    /// <param name="delay">延时</param>
    /// <param name="destroy">消失时间</param>
    /// <param name="name">绘图名字</param>
    /// <param name="rotation">旋转角度</param>
    /// <param name="width">线条宽度</param>
    /// <param name="length">线条长度</param>
    /// <param name="byTime">是否随时间扩充</param>
    /// <param name="byY">是否随距离扩充</param>
    /// <param name="isSafe">是否安全色</param>
    /// <param name="draw">是否直接绘制</param>
    /// <returns></returns>
    public static DrawPropertiesEdit DrawLine(this ScriptAccessory sa,
        object ownerObj, object targetObj, int delay, int destroy, string name, float rotation,
        float width, float length, bool isSafe = false, bool byTime = false, bool byY = false, bool draw = true)
        => sa.DrawOwnerBase(ownerObj, targetObj, delay, destroy, name, 1, rotation, width, length, 0, 0,
            DrawModeEnum.Default, DrawTypeEnum.Line, isSafe, byTime, byY, draw);

    /// <summary>
    /// 返回两对象间连线绘图
    /// </summary>
    /// <param name="sa"></param>
    /// <param name="ownerObj">起始源</param>
    /// <param name="targetObj">目标源</param>
    /// <param name="delay">延时</param>
    /// <param name="destroy">消失时间</param>
    /// <param name="name">绘图名字</param>
    /// <param name="width">线宽</param>
    /// <param name="isSafe">是否安全色</param>
    /// <param name="draw">是否直接绘制</param>
    /// <returns></returns>
    public static DrawPropertiesEdit DrawConnection(this ScriptAccessory sa, object ownerObj, object targetObj,
        int delay, int destroy, string name, float width = 1f, bool isSafe = false, bool draw = true)
        => sa.DrawOwnerBase(ownerObj, targetObj, delay, destroy, name, 0, 0, width, width,
            0, 0, DrawModeEnum.Imgui, DrawTypeEnum.Line, isSafe, false, true, draw);

    /// <summary>
    /// 赋予输入的dp以ownerId为源的远近目标绘图
    /// </summary>
    /// <param name="self"></param>
    /// <param name="isNearOrder">从owner计算，近顺序或远顺序</param>
    /// <param name="orderIdx">从1开始</param>
    /// <returns></returns>
    public static DrawPropertiesEdit SetOwnersDistanceOrder(this DrawPropertiesEdit self, bool isNearOrder,
        uint orderIdx)
    {
        self.CentreResolvePattern = isNearOrder
            ? PositionResolvePatternEnum.PlayerNearestOrder
            : PositionResolvePatternEnum.PlayerFarestOrder;
        self.CentreOrderIndex = orderIdx;
        return self;
    }

    /// <summary>
    /// 赋予输入的dp以ownerId为源的仇恨顺序绘图
    /// </summary>
    /// <param name="self"></param>
    /// <param name="orderIdx">仇恨顺序，从1开始</param>
    /// <returns></returns>
    public static DrawPropertiesEdit SetOwnersEnmityOrder(this DrawPropertiesEdit self, uint orderIdx)
    {
        self.CentreResolvePattern = PositionResolvePatternEnum.OwnerEnmityOrder;
        self.CentreOrderIndex = orderIdx;
        return self;
    }

    /// <summary>
    /// 赋予输入的dp以position为源的远近目标绘图
    /// </summary>
    /// <param name="self"></param>
    /// <param name="isNearOrder">从owner计算，近顺序或远顺序</param>
    /// <param name="orderIdx">从1开始</param>
    /// <returns></returns>
    public static DrawPropertiesEdit SetPositionDistanceOrder(this DrawPropertiesEdit self, bool isNearOrder,
        uint orderIdx)
    {
        self.TargetResolvePattern = isNearOrder
            ? PositionResolvePatternEnum.PlayerNearestOrder
            : PositionResolvePatternEnum.PlayerFarestOrder;
        self.TargetOrderIndex = orderIdx;
        return self;
    }

    /// <summary>
    /// 赋予输入的dp以ownerId施法目标为源的绘图
    /// </summary>
    /// <param name="self"></param>
    /// <returns></returns>
    public static DrawPropertiesEdit SetOwnersTarget(this DrawPropertiesEdit self)
    {
        self.TargetResolvePattern = PositionResolvePatternEnum.OwnerTarget;
        return self;
    }
}

#endregion 绘图函数

#region 标点函数

public static class MarkerHelper
{
    public static void LocalMarkClear(this ScriptAccessory sa)
    {
        sa.Log.Debug($"删除本地标点。");
        sa.Method.Mark(0xE000000, KodaMarkType.Attack1, true);
        sa.Method.Mark(0xE000000, KodaMarkType.Attack2, true);
        sa.Method.Mark(0xE000000, KodaMarkType.Attack3, true);
        sa.Method.Mark(0xE000000, KodaMarkType.Attack4, true);
        sa.Method.Mark(0xE000000, KodaMarkType.Attack5, true);
        sa.Method.Mark(0xE000000, KodaMarkType.Attack6, true);
        sa.Method.Mark(0xE000000, KodaMarkType.Attack7, true);
        sa.Method.Mark(0xE000000, KodaMarkType.Attack8, true);
        sa.Method.Mark(0xE000000, KodaMarkType.Bind1, true);
        sa.Method.Mark(0xE000000, KodaMarkType.Bind2, true);
        sa.Method.Mark(0xE000000, KodaMarkType.Bind3, true);
        sa.Method.Mark(0xE000000, KodaMarkType.Stop1, true);
        sa.Method.Mark(0xE000000, KodaMarkType.Stop2, true);
        sa.Method.Mark(0xE000000, KodaMarkType.Square, true);
        sa.Method.Mark(0xE000000, KodaMarkType.Circle, true);
        sa.Method.Mark(0xE000000, KodaMarkType.Cross, true);
        sa.Method.Mark(0xE000000, KodaMarkType.Triangle, true);
    }

    /// <summary>
    /// 清除本地（仅本人可见）所有标记。通过调用 Mark 接口并传入特殊的本地对象 id（0xE000000）。
    /// 非 destructive，仅影响本地显示。
    /// </summary>

    public static void MarkClear(this ScriptAccessory sa,
        bool enable = true, bool local = false, bool localString = false)
    {
        if (!enable) return;
        sa.Log.Debug($"接收命令：删除标点");

        if (local)
        {
            if (localString)
                sa.Log.Debug($"[字符模拟] 删除本地标点。");
            else
                sa.LocalMarkClear();
        }
        else
            sa.Method.MarkClear();
    }

    /// <summary>
    /// 清除标记的入口方法。
    /// - enable: 是否允许执行
    /// - local: 是否仅本地清除（true=本地，false=共享）
    /// - localString: 如果为 true 则仅在日志中模拟操作，不实际调用 Mark API
    /// </summary>

    public static void MarkPlayerByIdx(this ScriptAccessory sa, int idx, KodaMarkType marker,
        bool enable = true, bool local = false, bool localString = false)
    {
        if (!enable) return;
        if (localString)
            sa.Log.Debug($"[本地字符模拟] 为{idx}({sa.GetPlayerJobByIndex(idx)})标上{marker}。");
        else
            sa.Method.Mark(sa.Data.PartyList[idx], marker, local);
    }

    /// <summary>
    /// 根据队伍索引为玩家标记（可选择本地或共享）。
    /// </summary>

    public static void MarkPlayerById(ScriptAccessory sa, uint id, KodaMarkType marker,
        bool enable = true, bool local = false, bool localString = false)
    {
        if (!enable) return;
        if (localString)
            sa.Log.Debug($"[本地字符模拟] 为{sa.GetPlayerIdIndex(id)}({sa.GetPlayerJobById(id)})标上{marker}。");
        else
            sa.Method.Mark(id, marker, local);
    }

    /// <summary>
    /// 直接通过玩家 id 为玩家标记（可选择本地或共享）。
    /// </summary>

    public static int GetMarkedPlayerIndex(this ScriptAccessory sa, List<KodaMarkType> markerList, KodaMarkType marker)
    {
        return markerList.IndexOf(marker);
    }

    /// <summary>
    /// 在给定的标记列表中查找某种标记对应的玩家索引（如果存在）。
    /// 通常 markerList 为当前分配的标记顺序。
    /// </summary>
}

#endregion

#region 特殊函数

public static class SpecialFunction
{
    public static void SetTargetable(this ScriptAccessory sa, IGameObject? obj, bool targetable)
    {
        if (obj == null || !obj.IsValid())
        {
            sa.Log.Error($"传入的IGameObject不合法。");
            return;
        }
        unsafe
        {
            GameObject* charaStruct = (GameObject*)obj.Address;
            if (targetable)
            {
                if (obj.IsDead || obj.IsTargetable) return;
                charaStruct->TargetableStatus |= ObjectTargetableFlags.IsTargetable;
            }
            else
            {
                if (!obj.IsTargetable) return;
                charaStruct->TargetableStatus &= ~ObjectTargetableFlags.IsTargetable;
            }
        }
        sa.Log.Debug($"SetTargetable {targetable} => {obj.Name} {obj}");
    }

    /// <summary>
    /// 修改对象的可选取(targetable)状态。
    /// - obj 必须为有效对象。
    /// - targetable=true 设置对象为可目标，false 则移除可目标标志。
    /// 直接操纵底层 GameObject 结构的 TargetableStatus 位域。
    /// </summary>

    public static unsafe void SetModelScale(ScriptAccessory sa, uint dataId, float scale, float VfxScale)
    {
        sa.Method.RunOnMainThreadAsync(() =>
        {
            var obj = sa.Data.Objects.FirstOrDefault(o => o.DataId == dataId);
            if (obj == null) return;

            var gameObj = (GameObject*)obj.Address;
            if (gameObj == null || !gameObj->IsReadyToDraw()) return;

            gameObj->Scale = scale;
            gameObj->VfxScale = VfxScale;

            if (gameObj->IsCharacter())
            {
                var chara = (BattleChara*)gameObj;
                chara->Character.CharacterData.ModelScale = scale;
            }

            gameObj->DisableDraw();
            gameObj->EnableDraw();
        });
    }

    /// <summary>
    /// 在主线程异步修改与 dataId 匹配的对象模型缩放和 VFX 缩放。
    /// 仅在对象存在且已准备好绘制时生效；修改后会重启对象的绘制以让改动生效。
    /// </summary>

    public static void SetRotation(this ScriptAccessory sa, IGameObject? obj, float radian, bool show = false)
    {
        if (obj == null || !obj.IsValid())
        {
            sa.Log.Error($"传入的IGameObject不合法。");
            return;
        }
        unsafe
        {
            GameObject* charaStruct = (GameObject*)obj.Address;
            charaStruct->SetRotation(radian);
        }
        sa.Log.Debug($"改变面向 {obj.Name.TextValue} | {obj.EntityId} => {radian.RadToDeg()}");

        if (!show) return;
        var ownerObj = sa.GetById(obj.EntityId);
        if (ownerObj == null) return;
        var dp = sa.DrawGuidance(ownerObj, 0, 0, 2000, $"改变面向 {obj.Name.TextValue}", radian, draw: false);
        dp.FixRotation = true;
        sa.Method.SendDraw(DrawModeEnum.Imgui, DrawTypeEnum.Arrow, dp);

    }

    /// <summary>
    /// 设置对象的朝向（弧度）。可选参数 show 表示是否在地图上显示一条箭头绘图以便可视化朝向修改。
    /// </summary>

    public static void SetPosition(this ScriptAccessory sa, IGameObject? obj, Vector3 position, bool show = false)
    {
        if (obj == null || !obj.IsValid())
        {
            sa.Log.Error($"传入的IGameObject不合法。");
            return;
        }
        unsafe
        {
            GameObject* charaStruct = (GameObject*)obj.Address;
            charaStruct->SetPosition(position.X, position.Y, position.Z);
        }
        sa.Log.Debug($"改变位置 => {obj.Name.TextValue} | {obj.EntityId} => {position}");

        if (!show) return;
        var dp = sa.DrawCircle(position, 0, 2000, $"传送点 {obj.Name.TextValue}", 0.5f, true, draw: false);
        sa.Method.SendDraw(DrawModeEnum.Imgui, DrawTypeEnum.Circle, dp);

    }

    /// <summary>
    /// 直接修改对象的位置（底层 SetPosition），并可选在地图上显示一个圆形标记以示意传送点。
    /// </summary>

    [Flags]
    public enum DrawState : uint
    {
        Invisibility = 0x00_00_00_02,
        IsLoading = 0x00_00_08_00,
        SomeNpcFlag = 0x00_00_01_00,
        MaybeCulled = 0x00_00_04_00,
        MaybeHiddenMinion = 0x00_00_80_00,
        MaybeHiddenSummon = 0x00_80_00_00,
    }

    public static unsafe DrawState* ActorDrawState(IGameObject actor)
        => (DrawState*)(&((GameObject*)actor.Address)->RenderFlags);

    /// <summary>
    /// 检查对象可见性（Read）
    /// </summary>
    /// <param name="sa">ScriptAccessory</param>
    /// <param name="obj">Obj need check</param>
    /// <param name="checkVisible">true=检查可见，false=检查不可见</param>
    /// <returns>如果符合检查条件返回 True</returns>
    public static unsafe bool IsActorVisible(this ScriptAccessory sa, IGameObject? obj, bool checkVisible = true)
    {
        if (obj == null) return false;

        try
        {
            var state = *ActorDrawState(obj);
            bool isVisible = (state & DrawState.Invisibility) == 0;

            return checkVisible ? isVisible : !isVisible;
        }
        catch (Exception e)
        {
            sa.Log.Error($" {e} ");
            return false;
        }
    }

    /// <summary>
    /// 检查对象的可见性（读取 DrawState 中的 Invisibility 位）。
    /// - checkVisible = true: 检查是否可见
    /// - checkVisible = false: 检查是否不可见
    /// 返回 true 表示符合期望可见性。
    /// </summary>

    /// <summary>
    /// 设置对象可见性（Write）
    /// </summary>
    public static unsafe void WriteVisible(this ScriptAccessory sa, IGameObject? actor, bool visible)
    {
        if (actor == null) return;

        try
        {
            var statePtr = ActorDrawState(actor);
            if (visible)
                *statePtr &= ~DrawState.Invisibility;
            else
                *statePtr |= DrawState.Invisibility;
        }
        catch (Exception e)
        {
            sa.Log.Error($" {e} ");
            throw;
        }
    }

    /// <summary>
    /// 写入对象的可见性（覆盖 Invisibility 位），立即生效。
    /// </summary>

    /// <summary>
    /// Check DrawState
    /// </summary>
    public static unsafe bool HasDrawState(this ScriptAccessory sa, IGameObject? actor, DrawState state)
    {
        if (actor == null) return false;

        try
        {
            return (*ActorDrawState(actor) & state) != 0;
        }
        catch (Exception e)
        {
            sa.Log.Error($" {e} ");
            return false;
        }
    }

    /// <summary>
    /// 检查对象的 DrawState 是否包含指定的位标志。
    /// </summary>
}

#endregion 特殊函数


public static class NamazuHelper
{
    /// <summary>
    /// 简易 HTTP 命令封装，用于向本地 Namazu (或类似服务) 发送命令（如放置路标）。
    /// 构造时指定目标 URL、命令与参数，调用 PostCommand 将以 POST 方式发送。
    /// </summary>
    public class NamazuCommand(ScriptAccessory accessory, string url, string command, string param)
    {
        private ScriptAccessory accessory { get; set; } = accessory;
        private string _url = url;

        public void PostCommand()
        {
            var url = $"{_url}/{command}";
            accessory.Log.Debug($"向{url}发送{param}");
            accessory.Method.HttpPost(url, param);
        }
    }

    public class Waymark
    {
        public ScriptAccessory accessory { get; set; }
        private Dictionary<string, object> _jsonObj = new();
        private string? _jsonPayload;

        public Waymark(ScriptAccessory _accessory)
        {
            accessory = _accessory;
        }

        /// <summary>
        /// 添加一个路标坐标到内部 JSON 对象，type 支持 A/B/C/D/One/Two/Three/Four。
        /// </summary>

        public void AddWaymarkType(string type, Vector3 pos, bool active = true)
        {
            string[] validTypes = ["A", "B", "C", "D", "One", "Two", "Three", "Four"];
            var waymarkType = type;
            if (!validTypes.Contains(type)) return;
            _jsonObj[waymarkType] = new Dictionary<string, object>
            {
                { "X", pos.X },
                { "Y", pos.Y },
                { "Z", pos.Z },
                { "Active", active }
            };
        }

        public void SetJsonPayload(bool local = true, bool log = true)
        {
            _jsonObj["LocalOnly"] = local;
            _jsonObj["Log"] = log;
            _jsonPayload = JsonConvert.SerializeObject(_jsonObj);
        }

        /// <summary>
        /// 将内部路标字典序列化为 JSON，有需要时设置 LocalOnly/Log 字段。
        /// </summary>

        public string? GetJsonPayload()
        {
            if (_jsonPayload == null)
                SetJsonPayload();
            return _jsonPayload;
        }

        /// <summary>
        /// 获取已序列化的 JSON 字符串，如尚未序列化则自动构建。
        /// </summary>

        public void PostWaymarkCommand(int port)
        {
            var param = GetJsonPayload();
            if (param == null) return;
            var post = new NamazuCommand(accessory, $"http://127.0.0.1:{port}", "place", param);
            post.PostCommand();
        }

        /// <summary>
        /// 向本机指定端口的 Namazu 服务发送放置路标命令。
        /// </summary>

        public void ClearWaymarks(int port)
        {
            var post = new NamazuCommand(accessory, $"http://127.0.0.1:{port}", "place", "clear");
            post.PostCommand();
        }

        /// <summary>
        /// 清空本机 Namazu 服务上的所有路标（发送 clear 命令）。
        /// </summary>
    }
}

public static class DrawHelper
{
    /// <summary>
    /// 绘制一条矩形形状的光束（Beam）从 sourcePosition 指向 targetPosition，用于表示直线轨迹或指引路径。
    /// </summary>
    public static void DrawBeam(ScriptAccessory accessory, Vector3 sourcePosition, Vector3 targetPosition, string name = "Light's Course", int duration = 6700, Vector4? color = null, int delay = 0)
    {
        var dp = accessory.Data.GetDefaultDrawProperties();
        dp.Name = name;
        dp.Color = color ?? accessory.Data.DefaultDangerColor;
        dp.Position = sourcePosition;
        dp.TargetPosition = targetPosition;
        dp.Scale = new Vector2(10, 50);
        dp.Delay = delay;
        dp.DestoryAt = duration;
        accessory.Method.SendDraw(DrawModeEnum.Default, DrawTypeEnum.Rect, dp);
    }

    public static void DrawCircle(ScriptAccessory accessory, Vector3 position, Vector2 scale, int duration, string name, Vector4? color = null, bool scaleByTime = true, int delay = 0, DrawModeEnum drawmode = DrawModeEnum.Default, Vector3? offset = null)
    {
        var dp = accessory.Data.GetDefaultDrawProperties();
        dp.Name = name;
        dp.Color = color ?? accessory.Data.DefaultDangerColor;
        dp.Position = position;
        dp.Scale = scale;
        dp.Delay = delay;
        dp.DestoryAt = duration;
        dp.Offset = offset ?? new Vector3(0, 0, 0);
        if (scaleByTime) dp.ScaleMode = ScaleMode.ByTime;
        accessory.Method.SendDraw(drawmode, DrawTypeEnum.Circle, dp);
    }

    public static void DrawDisplacement(ScriptAccessory accessory, Vector3 targetPos, Vector2 scale, int duration, string name, Vector4? color = null, int delay = 0, DrawModeEnum drawmode = DrawModeEnum.Imgui)
    {
        var dp = accessory.Data.GetDefaultDrawProperties();
        dp.Name = name;
        dp.Owner = accessory.Data.Me;
        dp.Color = color ?? accessory.Data.DefaultSafeColor;
        dp.ScaleMode |= ScaleMode.YByDistance;
        dp.TargetPosition = targetPos;
        dp.Scale = scale;
        dp.Delay = delay;
        dp.DestoryAt = duration;
        accessory.Method.SendDraw(drawmode, DrawTypeEnum.Displacement, dp);
    }

    /// <summary>
    /// 在玩家当前位置相对于目标位置绘制位移指示（Displacement），常用于显示要移动到的点或位移箭头的终点。
    /// 使用 SafeColor 作为默认颜色并开启按 Y 距离缩放。
    /// </summary>

    public static void DrawDisplacementby2points(ScriptAccessory accessory, Vector3 origin, Vector3 target, Vector2 scale, int duration, string name, Vector4? color = null, int delay = 0)
    {
        var dp = accessory.Data.GetDefaultDrawProperties();
        dp.Name = name;
        dp.Position = origin;
        dp.Color = color ?? accessory.Data.DefaultSafeColor;
        dp.ScaleMode |= ScaleMode.YByDistance;
        dp.TargetPosition = target;
        dp.Scale = scale;
        dp.Delay = delay;
        dp.DestoryAt = duration;
        accessory.Method.SendDraw(DrawModeEnum.Imgui, DrawTypeEnum.Displacement, dp);
    }

    /// <summary>
    /// 根据两个点（起点 origin 与终点 target）绘制位移指示。
    /// 与 DrawDisplacement 区别是显式指定了起点位置而非使用玩家为 owner。
    /// </summary>

    public static void DrawDisplacementObject(ScriptAccessory accessory, ulong target, Vector2 scale, int duration, string name, float? rotation = null, Vector4? color = null, int delay = 0, bool fix = false, DrawModeEnum drawmode = DrawModeEnum.Imgui)
    {
        var dp = accessory.Data.GetDefaultDrawProperties();
        dp.Name = name;
        dp.Owner = accessory.Data.Me;
        dp.Color = color ?? accessory.Data.DefaultSafeColor;
        dp.ScaleMode |= ScaleMode.YByDistance;
        dp.TargetObject = target;
        dp.Scale = scale;
        if (rotation.HasValue) dp.Rotation = rotation.Value;
        dp.Delay = delay;
        dp.FixRotation = fix;
        dp.DestoryAt = duration;
        accessory.Method.SendDraw(drawmode, DrawTypeEnum.Displacement, dp);
    }

    /// <summary>
    /// 在以玩家为 Owner 的上下文中，为指定目标对象 target 绘制位移提示（Target 为对象 ID）。
    /// 可选传入 rotation 与 fix 参数以固定朝向显示。
    /// </summary>

    public static void DrawRect(ScriptAccessory accessory, Vector3 position, Vector3 targetPos, Vector2 scale, int duration, string name, Vector4? color = null, int delay = 0)
    {
        var dp = accessory.Data.GetDefaultDrawProperties();
        dp.Name = name;
        dp.Color = color ?? accessory.Data.DefaultDangerColor;
        dp.Position = position;
        dp.TargetPosition = targetPos;
        dp.Scale = scale;
        dp.Delay = delay;
        dp.DestoryAt = duration;
        accessory.Method.SendDraw(DrawModeEnum.Default, DrawTypeEnum.Rect, dp);
    }

    /// <summary>
    /// 在指定位置 position 与目标位置 targetPos 之间绘制矩形（Rect），常用于表示直线型的攻击范围或推进方向。
    /// </summary>

    public static void DrawRectObjectNoTarget(ScriptAccessory accessory, ulong owner, Vector2 scale, int duration, string name, Vector4? color = null, int delay = 0, ScaleMode scalemode = ScaleMode.None, Vector3? offset = null)
    {
        var dp = accessory.Data.GetDefaultDrawProperties();
        dp.Name = name;
        dp.Color = color ?? accessory.Data.DefaultDangerColor;
        dp.Owner = owner;
        dp.Scale = scale;
        dp.Delay = delay;
        dp.DestoryAt = duration;
        dp.ScaleMode = scalemode;
        dp.Offset = offset ?? new Vector3(0, 0, 0);
        accessory.Method.SendDraw(DrawModeEnum.Default, DrawTypeEnum.Rect, dp);
    }

    /// <summary>
    /// 在指定对象 owner 的位置绘制不带目标的矩形（仅以 owner 为起点），适用于以 NPC/玩家为基准的矩形范围标记。
    /// </summary>

    public static void DrawRectObjectNoTargetWithRot(ScriptAccessory accessory, ulong owner, Vector2 scale, float rotation, int duration, string name, Vector4? color = null, int delay = 0, ScaleMode scalemode = ScaleMode.None, Vector3? offset = null)
    {
        var dp = accessory.Data.GetDefaultDrawProperties();
        dp.Name = name;
        dp.Color = color ?? accessory.Data.DefaultDangerColor;
        dp.Owner = owner;
        dp.Scale = scale;
        dp.Rotation = rotation;
        dp.Delay = delay;
        dp.DestoryAt = duration;
        dp.ScaleMode = scalemode;
        dp.Offset = offset ?? new Vector3(0, 0, 0);
        accessory.Method.SendDraw(DrawModeEnum.Default, DrawTypeEnum.Rect, dp);
    }

    /// <summary>
    /// 与 DrawRectObjectNoTarget 相似，但额外接受 rotation 参数以指定矩形朝向。
    /// </summary>

    public static void DrawRectPosNoTarget(ScriptAccessory accessory, Vector3 pos, Vector2 scale, float rotation, int duration, string name, Vector4? color = null, int delay = 0, ScaleMode scalemode = ScaleMode.None, Vector3? offset = null, DrawModeEnum drawMode = DrawModeEnum.Default)
    {
        var dp = accessory.Data.GetDefaultDrawProperties();
        dp.Name = name;
        dp.Color = color ?? accessory.Data.DefaultDangerColor;
        dp.Position = pos;
        dp.Scale = scale;
        dp.Delay = delay;
        dp.Rotation = rotation;
        dp.DestoryAt = duration;
        dp.ScaleMode = scalemode;
        dp.Offset = offset ?? new Vector3(0, 0, 0);
        accessory.Method.SendDraw(drawMode, DrawTypeEnum.Rect, dp);
    }

    /// <summary>
    /// 在指定位置 pos 绘制矩形（无目标），可指定旋转与缩放模式。
    /// </summary>

    public static void DrawRectPosTarget(ScriptAccessory accessory, Vector3 pos, Vector3 targetpos, Vector2 scale, int duration, string name, Vector4? color = null, int delay = 0, ScaleMode scalemode = ScaleMode.None, Vector3? offset = null, DrawModeEnum drawMode = DrawModeEnum.Default)
    {
        var dp = accessory.Data.GetDefaultDrawProperties();
        dp.Name = name;
        dp.Color = color ?? accessory.Data.DefaultDangerColor;
        dp.Position = pos;
        dp.TargetPosition = targetpos;
        dp.Scale = scale;
        dp.Delay = delay;
        dp.DestoryAt = duration;
        dp.ScaleMode = scalemode;
        dp.Offset = offset ?? new Vector3(0, 0, 0);
        accessory.Method.SendDraw(drawMode, DrawTypeEnum.Rect, dp);
    }

    /// <summary>
    /// 在指定位置 pos 到 targetpos 绘制矩形（带目标位置的矩形），常用于表示从某点发出的长直线范围。
    /// </summary>

    public static void DrawRectObjectTarget(ScriptAccessory accessory, ulong owner, ulong target, Vector2 scale, int duration, string name, Vector4? color = null, int delay = 0, ScaleMode scalemode = ScaleMode.None)
    {
        var dp = accessory.Data.GetDefaultDrawProperties();
        dp.Name = name;
        dp.Color = color ?? accessory.Data.DefaultDangerColor;
        dp.Owner = owner;
        dp.TargetObject = target;
        dp.Scale = scale;
        dp.Delay = delay;
        dp.DestoryAt = duration;
        dp.ScaleMode = scalemode;
        accessory.Method.SendDraw(DrawModeEnum.Default, DrawTypeEnum.Rect, dp);
    }

    /// <summary>
    /// 在 owner 与 target 对象之间绘制矩形（以对象为目标）。
    /// </summary>

    public static void DrawRectObjectTargetPos(ScriptAccessory accessory, ulong owner, Vector3 targetPos, Vector2 scale, int duration, string name,
                                                Vector4? color = null, int delay = 0, ScaleMode scalemode = ScaleMode.None)
    {
        var dp = accessory.Data.GetDefaultDrawProperties();
        dp.Name = name;
        dp.Color = color ?? accessory.Data.DefaultDangerColor;
        dp.Owner = owner;
        dp.TargetPosition = targetPos;
        dp.Scale = scale;
        dp.Delay = delay;
        dp.DestoryAt = duration;
        dp.ScaleMode = scalemode;
        accessory.Method.SendDraw(DrawModeEnum.Default, DrawTypeEnum.Rect, dp);
    }

    /// <summary>
    /// 在 owner 对象与指定目标位置 targetPos 之间绘制矩形（以目标位置为准）。
    /// </summary>

    public static void DrawFan(ScriptAccessory accessory, Vector3 position, float rotation, Vector2 scale, float angle,
                                int duration, string name, Vector4? color = null, int delay = 0,
                                bool fix = false, Vector3? offset = null, DrawModeEnum drawmode = DrawModeEnum.Default, bool scaleByTime = false)
    {
        var dp = accessory.Data.GetDefaultDrawProperties();
        dp.Name = name;
        dp.Color = color ?? accessory.Data.DefaultDangerColor;
        dp.Position = position;
        dp.Rotation = rotation;
        dp.Scale = scale;
        dp.Radian = angle * (float.Pi / 180);
        dp.Delay = delay;
        dp.DestoryAt = duration;
        dp.FixRotation = fix;
        dp.Offset = offset ?? new Vector3(0, 0, 0);
        if (scaleByTime) dp.ScaleMode = ScaleMode.ByTime;
        accessory.Method.SendDraw(drawmode, DrawTypeEnum.Fan, dp);
    }

    /// <summary>
    /// 在指定位置绘制扇形（Fan），常用于表示锥形攻击范围。
    /// 参数 angle 为角度值（degree），内部会转换为弧度。
    /// </summary>

    public static void DrawFanNoRot(ScriptAccessory accessory, Vector3 position, Vector2 scale, float angle, int duration, string name, Vector4? color = null, int delay = 0, bool fix = false)
    {
        var dp = accessory.Data.GetDefaultDrawProperties();
        dp.Name = name;
        dp.Color = color ?? accessory.Data.DefaultDangerColor;
        dp.Position = position;
        dp.Scale = scale;
        dp.Radian = angle * (float.Pi / 180);
        dp.Delay = delay;
        dp.DestoryAt = duration;
        dp.FixRotation = fix;
        accessory.Method.SendDraw(DrawModeEnum.Default, DrawTypeEnum.Fan, dp);
    }

    /// <summary>
    /// 在指定位置绘制扇形（不带旋转参数），适用于固定朝向或使用默认朝向的扇形。
    /// </summary>

    public static void DrawFanObjectNoRot(ScriptAccessory accessory, ulong owner, Vector2 scale, float angle, int duration, string name, Vector4? color = null, int delay = 0, bool fix = false)
    {
        var dp = accessory.Data.GetDefaultDrawProperties();
        dp.Name = name;
        dp.Color = color ?? accessory.Data.DefaultDangerColor;
        dp.Owner = owner;
        dp.Scale = scale;
        dp.Radian = angle * (float.Pi / 180);
        dp.Delay = delay;
        dp.DestoryAt = duration;
        dp.FixRotation = fix;
        accessory.Method.SendDraw(DrawModeEnum.Default, DrawTypeEnum.Fan, dp);
    }

    /// <summary>
    /// 在以 owner 对象为中心的位置绘制扇形（不带 rotation），用于以实体为基准的扇形范围显示。
    /// </summary>

    public static void DrawFanObject(ScriptAccessory accessory, ulong owner, float rotation,
        Vector2 scale, float angle, int duration, string name, Vector4? color = null,
        int delay = 0, bool scaleByTime = true, bool fix = false, Vector3? offset = null, DrawModeEnum drawmode = DrawModeEnum.Default)
    {
        var dp = accessory.Data.GetDefaultDrawProperties();
        dp.Name = name;
        dp.Color = color ?? accessory.Data.DefaultDangerColor;
        dp.Owner = owner;
        dp.Rotation = rotation;
        dp.Scale = scale;
        dp.Radian = angle * (float.Pi / 180);
        dp.Delay = delay;
        dp.DestoryAt = duration;
        dp.FixRotation = fix;
        dp.Offset = offset ?? new Vector3(0, 0, 0);
        if (scaleByTime) dp.ScaleMode = ScaleMode.ByTime;
        accessory.Method.SendDraw(drawmode, DrawTypeEnum.Fan, dp);
    }

    /// <summary>
    /// 在以 owner 对象为中心的位置绘制带 rotation 的扇形（可指定偏移与是否随时间扩展）。
    /// </summary>

    public static void DrawFanPos(ScriptAccessory accessory, Vector3 position, Vector3 targetPosition, float rotation,
        Vector2 scale, float angle, int duration, string name, Vector4? color = null,
        int delay = 0, bool scaleByTime = true, bool fix = false, Vector3? offset = null, DrawModeEnum drawmode = DrawModeEnum.Default)
    {
        var dp = accessory.Data.GetDefaultDrawProperties();
        dp.Name = name;
        dp.Color = color ?? accessory.Data.DefaultDangerColor;
        dp.Position = position;
        dp.TargetPosition = targetPosition;
        dp.Rotation = rotation;
        dp.Scale = scale;
        dp.Radian = angle * (float.Pi / 180);
        dp.Delay = delay;
        dp.DestoryAt = duration;
        dp.FixRotation = fix;
        dp.Offset = offset ?? new Vector3(0, 0, 0);
        if (scaleByTime) dp.ScaleMode = ScaleMode.ByTime;
        accessory.Method.SendDraw(drawmode, DrawTypeEnum.Fan, dp);
    }

    /// <summary>
    /// 在指定起点 position 与目标 targetPosition 之间绘制扇形，支持 rotation 与偏移。
    /// </summary>

    public static void DrawLine(ScriptAccessory accessory, Vector3 startPosition, Vector3 endPosition, float width, int duration, string name, Vector4? color = null, int delay = 0)
    {
        var dp = accessory.Data.GetDefaultDrawProperties();
        dp.Name = name;
        dp.Color = color ?? accessory.Data.DefaultDangerColor;
        dp.Position = startPosition;
        dp.TargetPosition = endPosition;
        dp.Scale = new Vector2(width, 1);
        dp.Delay = delay;
        dp.DestoryAt = duration;
        accessory.Method.SendDraw(DrawModeEnum.Default, DrawTypeEnum.Line, dp);
    }

    /// <summary>
    /// 在两点之间绘制直线（Line），width 指示线宽。
    /// </summary>

    public static void DrawArrow(ScriptAccessory accessory, Vector3 startPosition, Vector3 endPosition, float x, float y, int duration, string name, Vector4? color = null, int delay = 0)
    {
        var dp = accessory.Data.GetDefaultDrawProperties();
        dp.Name = name;
        dp.Color = color ?? accessory.Data.DefaultDangerColor;
        dp.Position = startPosition;
        dp.TargetPosition = endPosition;
        dp.Scale = new Vector2(x, y);
        dp.Delay = delay;
        dp.DestoryAt = duration;
        accessory.Method.SendDraw(DrawModeEnum.Default, DrawTypeEnum.Arrow, dp);
    }

    /// <summary>
    /// 在两点之间绘制箭头（Arrow），用于指示方向或路径。
    /// </summary>

    public static void DrawCircleObject(ScriptAccessory accessory, ulong? ob, Vector2 scale, int duration, string name, Vector4? color = null, bool scaleByTime = true, int delay = 0)
    {
        if (ob == null) return;
        var dp = accessory.Data.GetDefaultDrawProperties();
        dp.Name = name;
        dp.Color = color ?? accessory.Data.DefaultDangerColor;
        dp.Owner = ob.Value;
        dp.Scale = scale;
        dp.Delay = delay;
        dp.DestoryAt = duration;
        if (scaleByTime) dp.ScaleMode = ScaleMode.ByTime;
        accessory.Method.SendDraw(DrawModeEnum.Default, DrawTypeEnum.Circle, dp);
    }

    /// <summary>
    /// 在指定对象位置绘制圆形（Circle），当 ob 为 null 时不执行任何操作。
    /// </summary>

    public static void DrawDount(ScriptAccessory accessory, Vector3 position, Vector2 scale, Vector2 innerscale, int duration, string name, Vector4? color = null, bool scaleByTime = true, int delay = 0, DrawModeEnum drawmode = DrawModeEnum.Default)
    {
        var dp = accessory.Data.GetDefaultDrawProperties();
        dp.Name = name;
        dp.Color = color ?? accessory.Data.DefaultDangerColor;
        dp.Position = position;
        dp.Radian = 2 * float.Pi;
        dp.Scale = scale;
        dp.InnerScale = innerscale;
        dp.Delay = delay;
        dp.DestoryAt = duration;
        if (scaleByTime) dp.ScaleMode = ScaleMode.ByTime;
        accessory.Method.SendDraw(drawmode, DrawTypeEnum.Donut, dp);
    }

    /// <summary>
    /// 在指定位置绘制甜甜圈形（Donut）区域，outer 为外径，innerscale 为内径。
    /// </summary>

    public static void DrawDountPos(ScriptAccessory accessory, Vector3 position, Vector3 targetPosition, float rotation, Vector2 scale, float radian, Vector2 innerscale,
        int duration, string name, Vector4? color = null, bool scaleByTime = true, int delay = 0, Vector3? offset = null, DrawModeEnum drawmode = DrawModeEnum.Default)
    {
        var dp = accessory.Data.GetDefaultDrawProperties();
        dp.Name = name;
        dp.Color = color ?? accessory.Data.DefaultDangerColor;
        dp.Position = position;
        dp.TargetPosition = targetPosition;
        dp.Rotation = rotation;
        dp.Radian = radian;
        dp.Scale = scale;
        dp.InnerScale = innerscale;
        dp.Delay = delay;
        dp.DestoryAt = duration;
        if (scaleByTime) dp.ScaleMode = ScaleMode.ByTime;
        dp.Offset = offset ?? new Vector3(0, 0, 0);
        accessory.Method.SendDraw(drawmode, DrawTypeEnum.Donut, dp);
    }

    /// <summary>
    /// 在 position 指定的位置并以 targetPosition 为目标绘制甜甜圈（Donut），可指定 rotation 与 radian。
    /// </summary>

    public static void DrawDountObjectPos(ScriptAccessory accessory, ulong obj, Vector3 targetPosition, float rotation, Vector2 scale, float radian, Vector2 innerscale,
        int duration, string name, Vector4? color = null, bool scaleByTime = true, int delay = 0, Vector3? offset = null, DrawModeEnum drawmode = DrawModeEnum.Default)
    {
        var dp = accessory.Data.GetDefaultDrawProperties();
        dp.Name = name;
        dp.Color = color ?? accessory.Data.DefaultDangerColor;
        dp.Owner = obj;
        dp.TargetPosition = targetPosition;
        dp.Rotation = rotation;
        dp.Radian = radian;
        dp.Scale = scale;
        dp.InnerScale = innerscale;
        dp.Delay = delay;
        dp.DestoryAt = duration;
        if (scaleByTime) dp.ScaleMode = ScaleMode.ByTime;
        dp.Offset = offset ?? new Vector3(0, 0, 0);
        accessory.Method.SendDraw(drawmode, DrawTypeEnum.Donut, dp);
    }

    /// <summary>
    /// 在 owner 对象上绘制甜甜圈并指定目标位置 targetPosition 与旋转。
    /// </summary>

    public static void DrawDountObject(ScriptAccessory accessory, ulong? ob, Vector2 scale, Vector2 innerscale, int duration, string name, Vector4? color = null, bool scaleByTime = true, int delay = 0, DrawModeEnum drawmode = DrawModeEnum.Default)
    {
        if (ob == null) return;
        var dp = accessory.Data.GetDefaultDrawProperties();
        dp.Name = name;
        dp.Color = color ?? accessory.Data.DefaultDangerColor;
        dp.Owner = ob.Value;
        dp.Radian = 2 * float.Pi;
        dp.Scale = scale;
        dp.InnerScale = innerscale;
        dp.Delay = delay;
        dp.DestoryAt = duration;
        if (scaleByTime) dp.ScaleMode = ScaleMode.ByTime;
        accessory.Method.SendDraw(drawmode, DrawTypeEnum.Donut, dp);
    }

    /// <summary>
    /// 在指定对象上绘制甜甜圈（Donut），当 ob 为 null 时不执行操作。
    /// </summary>
}


#endregion 函数集

#region 扩展方法
public static class Extensions
{
    public static void TTS(this ScriptAccessory accessory, string text, bool isEdgeTTS)
    {
        /// <summary>
        /// 根据 isEdgeTTS 选择使用 EdgeTTS（更高质量的 TTS）或普通 TTS 接口播放文本。
        /// 这是对 ScriptAccessory.Method.TTS / EdgeTTS 的便捷包装。
        /// </summary>
        if (isEdgeTTS)
        {
            accessory.Method.EdgeTTS(text);
        }
        else
        {
            accessory.Method.TTS(text);
        }
    }
}

public static class ExtensionMethods
{
    public static float Round(this float value, float precision) => MathF.Round(value / precision) * precision;

    public static Vector3 ToDirection(this float rotation)
    {
        return new Vector3(
            MathF.Sin(rotation),
            0f,
            MathF.Cos(rotation)
        );
    }

    public static Vector3 Quantized(this Vector3 position, float gridSize = 1f)
    {
        return new Vector3(
            MathF.Round(position.X / gridSize) * gridSize,
            MathF.Round(position.Y / gridSize) * gridSize,
            MathF.Round(position.Z / gridSize) * gridSize
        );
    }

    /// <summary>
    /// 获取玩家的职业名称或简称
    /// </summary>
    public static string GetPlayerJob(
        this ScriptAccessory sa,
        IPlayerCharacter? playerObject,
        bool fullName = false
    )
    {
        if (playerObject == null) return "None";
        return fullName
            ? playerObject.ClassJob.Value.Name.ToString()
            : playerObject.ClassJob.Value.Abbreviation.ToString();
    }

    /// <summary>
    /// 判断玩家是否是坦克职业
    /// </summary>
    public static bool IsTank(IPlayerCharacter? playerObject)
    {
        if (playerObject == null) return false;
        return playerObject.ClassJob.Value.Role == 1;
    }
}

public unsafe static class ExtensionVisibleMethod
{
    public static bool IsCharacterVisible(this ICharacter chr)
    {
        /// <summary>
        /// 通过检测角色底层 DrawObject 的位标志判断角色是否可见。
        /// 注意：此方法直接读取内存，需谨慎使用并确保地址有效。
        /// </summary>
        var v = (IntPtr)(((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)chr.Address)->GameObject.DrawObject);
        if (v == IntPtr.Zero) return false;
        return Bitmask.IsBitSet(*(byte*)(v + 136), 0);
    }

    public static class Bitmask
    {
        /// <summary>
        /// 检查指定位置 pos 的位是否为 1。
        /// </summary>
        public static bool IsBitSet(ulong b, int pos)
        {
            return (b & (1UL << pos)) != 0;
        }

        /// <summary>
        /// 将指定位置 pos 的位设置为 1。
        /// </summary>
        public static void SetBit(ref ulong b, int pos)
        {
            b |= 1UL << pos;
        }

        /// <summary>
        /// 将指定位置 pos 的位重置为 0。
        /// </summary>
        public static void ResetBit(ref ulong b, int pos)
        {
            b &= ~(1UL << pos);
        }

        /// <summary>
        /// 检查 byte 类型值��� pos 位是否为 1。
        /// </summary>
        public static bool IsBitSet(byte b, int pos)
        {
            return (b & (1 << pos)) != 0;
        }

        /// <summary>
        /// 检查 short 类型值中 pos 位是否为 1。
        /// </summary>
        public static bool IsBitSet(short b, int pos)
        {
            return (b & (1 << pos)) != 0;
        }
    }
}
#endregion

#region 脚本版本检查
public static class ScriptVersionChecker
{
    private const string OnlineRepoUrl = "https://raw.githubusercontent.com/VeeverSW/Kodakku-Script/refs/heads/main/OnlineRepo.json";
    private static readonly HttpClient _httpClient = new HttpClient();

    /// <summary>
    /// 在线仓库脚本信息
    /// </summary>
    public class OnlineScriptInfo
    {
        public string Name { get; set; } = "";
        public string Guid { get; set; } = "";
        public string Version { get; set; } = "";
        public string Author { get; set; } = "";
        public string Repo { get; set; } = "";
        public string DownloadUrl { get; set; } = "";
        public string Note { get; set; } = "";
        public string UpdateInfo { get; set; } = "";
        public int[] TerritoryIds { get; set; } = Array.Empty<int>();
    }

    /// <summary>
    /// 版本
    /// </summary>
    public enum VersionCompareResult
    {
        /// <summary>当前版本较新或相同</summary>
        UpToDate,
        /// <summary>有新版本可用</summary>
        UpdateAvailable,
        /// <summary>未找到匹配的脚本</summary>
        NotFound,
        /// <summary>检查失败</summary>
        Error
    }

    /// <summary>
    /// 检查脚本版本
    /// </summary>
    /// <param name="sa">ScriptAccessory</param>
    /// <param name="guid">脚本GUID</param>
    /// <param name="currentVersion">当前版本号</param>
    /// <param name="showNotification">是否显示通知</param>
    /// <returns>版本比较结果</returns>
    public static async Task<(VersionCompareResult result, OnlineScriptInfo? onlineInfo)> CheckVersionAsync(
        ScriptAccessory sa,
        string guid,
        string currentVersion,
        bool showNotification = true)
    {
        try
        {
            sa.Log.Debug($"开始检查脚本版本 (GUID: {guid}, 当前版本: {currentVersion})");

            var response = await _httpClient.GetStringAsync(OnlineRepoUrl);
            var onlineScripts = JsonConvert.DeserializeObject<List<OnlineScriptInfo>>(response);

            if (onlineScripts == null || onlineScripts.Count == 0)
            {
                sa.Log.Error("无法解析在线仓库数据");
                return (VersionCompareResult.Error, null);
            }

            var onlineScript = onlineScripts.FirstOrDefault(s =>
                s.Guid.Equals(guid, StringComparison.OrdinalIgnoreCase));

            if (onlineScript == null)
            {
                sa.Log.Debug($"在线仓库中未找到 GUID 为 {guid} 的脚本");
                if (showNotification)
                {
                    sa.Method.TextInfo("该脚本未在在线仓库中注册", 3000);
                }
                return (VersionCompareResult.NotFound, null);
            }

            sa.Log.Debug($"找到在线脚本: {onlineScript.Name}, 在线版本: {onlineScript.Version}");

            var compareResult = CompareVersions(currentVersion, onlineScript.Version);

            if (compareResult < 0)
            {
                sa.Log.Debug($"发现新版本: {onlineScript.Version} 请及时更新 (当前: {currentVersion})");
                if (showNotification)
                {
                    sa.Method.TextInfo(
                        $"发现新版本 {onlineScript.Version} 请及时更新\n当前版本: {currentVersion}",
                        5000,
                        true);
                }
                return (VersionCompareResult.UpdateAvailable, onlineScript);
            }
            else
            {
                sa.Log.Debug($"当前版本已是最新 (当前: {currentVersion}, 在线: {onlineScript.Version})");

                return (VersionCompareResult.UpToDate, onlineScript);
            }
        }
        catch (HttpRequestException ex)
        {
            sa.Log.Error($"网络请求失败: {ex.Message}");
            if (showNotification)
            {
                sa.Method.TextInfo("版本检查失败: 网络错误", 3000, true);
            }
            return (VersionCompareResult.Error, null);
        }
        catch (Exception ex)
        {
            sa.Log.Error($"版本检查失败: {ex.Message}");
            if (showNotification)
            {
                sa.Method.TextInfo("版本检查失败", 3000, true);
            }
            return (VersionCompareResult.Error, null);
        }
    }

    /// <summary>
    /// 比较版本号
    /// </summary>
    /// <param name="version1">版本1 (例如: "0.0.0.3")</param>
    /// <param name="version2">版本2 (例如: "0.0.0.5")</param>
    /// <returns>负数: version1 < version2, 0: 相等, 正数: version1 > version2</returns>
    private static int CompareVersions(string version1, string version2)
    {
        var v1Parts = version1.Split('.').Select(p => int.TryParse(p, out var num) ? num : 0).ToArray();
        var v2Parts = version2.Split('.').Select(p => int.TryParse(p, out var num) ? num : 0).ToArray();

        int maxLength = Math.Max(v1Parts.Length, v2Parts.Length);

        for (int i = 0; i < maxLength; i++)
        {
            int v1Part = i < v1Parts.Length ? v1Parts[i] : 0;
            int v2Part = i < v2Parts.Length ? v2Parts[i] : 0;

            if (v1Part < v2Part) return -1;
            if (v1Part > v2Part) return 1;
        }

        return 0;
    }
}
#endregion
