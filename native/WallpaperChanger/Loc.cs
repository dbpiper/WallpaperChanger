using System;
using System.Collections.Generic;
using System.Threading;

namespace WallpaperChanger
{
    // Lightweight in-app localization for zh-CN / en / ja.
    // The GitHub-facing docs (README, release notes) stay bilingual EN/ZH;
    // only the application UI offers the three languages.
    //
    // Usage: Loc.Init() once after Config.Load(), then Loc.T("key") /
    // Loc.F("key", args) at any place a user-visible string is produced.
    // Missing keys fall back to English, then to the raw key so that a
    // forgotten translation is loud but never crashes the UI.
    public static class Loc
    {
        public const string Zh = "zh";
        public const string En = "en";
        public const string Ja = "ja";

        // Native names shown in the language combo; intentionally NOT
        // translated (each language refers to itself by its own name).
        public static readonly string[] LanguageDisplayNames = { "中文", "English", "日本語" };
        public static readonly string[] LanguageCodes = { Zh, En, Ja };

        private static readonly Dictionary<string, string> ZhMap = BuildZh();
        private static readonly Dictionary<string, string> EnMap = BuildEn();
        private static readonly Dictionary<string, string> JaMap = BuildJa();

        private static Dictionary<string, string> current = ZhMap;

        public static string Language { get; private set; } = Zh;

        // Read the persisted language (Config must be loaded); fall back to
        // OS UI language detection when unset or invalid.
        public static void Init()
        {
            string lang = Config.Language;
            if (lang != Zh && lang != En && lang != Ja) lang = Detect();
            SetLanguage(lang);
        }

        private static string Detect()
        {
            try
            {
                string two = Thread.CurrentThread.CurrentUICulture.TwoLetterISOLanguageName;
                if (two == "zh") return Zh;
                if (two == "ja") return Ja;
            }
            catch
            {
            }
            return En;
        }

        // The OS-derived default language, used by ConfigDefaults so the
        // language option has one default source like every other setting.
        public static string DefaultLanguage() { return Detect(); }

        public static void SetLanguage(string lang)
        {
            if (lang != Zh && lang != En && lang != Ja) lang = Detect();
            Language = lang;
            current = (lang == En) ? EnMap : (lang == Ja) ? JaMap : ZhMap;
        }

        public static string T(string key)
        {
            string v;
            if (current != null && current.TryGetValue(key, out v) && v != null) return v;
            if (EnMap.TryGetValue(key, out v) && v != null) return v;
            return key;
        }

        public static string F(string key, params object[] args)
        {
            return string.Format(T(key), args);
        }

        // ---- wallpaper style combo labels (index-locked to the enum) ----
        public static string[] StyleNames()
        {
            if (Language == En)
                return new string[] { "Fill (default)", "Fit", "Stretch", "Tile", "Center", "Span" };
            if (Language == Ja)
                return new string[] { "塗りつぶし（既定）", "合わせる", "引き伸ばし", "並べて表示", "中央に表示", "またぐ" };
            return new string[] { "填充（默认）", "适应", "拉伸", "平铺", "居中", "跨区" };
        }

        // ---- rotation interval combo labels (index-locked to minute values) ----
        public static string[] IntervalNames()
        {
            if (Language == En)
                return new string[] { "1 minute", "5 minutes", "10 minutes", "30 minutes", "1 hour", "6 hours", "12 hours", "24 hours" };
            if (Language == Ja)
                return new string[] { "1分", "5分", "10分", "30分", "1時間", "6時間", "12時間", "24時間" };
            return new string[] { "1 分钟", "5 分钟", "10 分钟", "30 分钟", "1 小时", "6 小时", "12 小时", "24 小时" };
        }

        // ================= Chinese =================
        private static Dictionary<string, string> BuildZh()
        {
            Dictionary<string, string> m = new Dictionary<string, string>();
            m["tray.tip"] = "WallpaperChanger - 壁纸轮换";

            m["main.source.group"] = "壁纸源";
            m["main.source.add"] = "添加...";
            m["main.source.remove"] = "删除选中";
            m["main.source.manage"] = "壁纸源管理";
            m["main.source.summary.none"] = "尚未添加壁纸源，点击上方按钮添加";
            m["main.source.summary"] = "共 {0} 个源 · 启用 {1} · 禁用 {2}";
            m["main.source.all.on"] = "所有壁纸源均已启用";
            m["main.manual.btn"] = "手动壁纸选择：已关闭";
            m["main.manual.btn.on"] = "手动壁纸选择：已选择 {0} 张壁纸";
            m["main.settings.group"] = "轮换设置";
            m["main.other.group"] = "其他设置";
            m["main.settings.style"] = "壁纸样式:";
            m["main.settings.interval"] = "切换频率:";
            m["main.settings.random"] = "随机图片顺序";
            m["main.settings.next"] = "下一张:";
            m["main.settings.prev"] = "上一张:";
            m["main.settings.autostart"] = "开机自动启动（启动文件夹快捷方式）";
            m["main.settings.language"] = "语言/Language:";
            m["main.btn.next"] = "下一张壁纸";
            m["main.btn.prev"] = "上一张壁纸";
            m["main.btn.save"] = "保存设置";
            m["main.btn.help"] = "帮助";
            m["main.theme.tip"] = "切换主题";
            m["main.hotkey.none"] = "无快捷键";

            m["status.saved"] = "设置已保存";
            m["status.savefail"] = "保存失败：配置目录不可写，设置未落盘";
            m["status.nothingnext"] = "池子里只有这一张壁纸，没有可切换的下一张";
            m["status.busy"] = "正在切换壁纸，请稍候…";
            m["update.err.timeout"] = "连接 GitHub 超时";
            m["update.err.http"] = "版本清单请求失败（HTTP {0}）";
            m["update.err.manifest"] = "版本清单格式无效";
            m["update.err.missing"] = "版本清单缺少版本号";
            m["update.err.nourl"] = "版本清单缺少安装包下载地址";
            m["update.err.nodigest"] = "版本清单缺少安装包 SHA-256";
            m["update.err.nosize"] = "版本清单缺少有效的安装包大小";
            m["update.err.size"] = "安装包大小不一致（清单 {0} 字节，实际 {1} 字节）";
            m["update.err.hash"] = "安装包 SHA-256 校验失败";
            m["hotkey.err.same"] = "上一张快捷键不能与下一张相同（都是 Ctrl+{0}）";
            m["hotkey.err.next"] = "下一张快捷键 Ctrl+{0} 注册失败（可能已被其他程序占用）";
            m["hotkey.err.prev"] = "上一张快捷键 Ctrl+{0} 注册失败（可能已被其他程序占用）";
            m["hotkey.err.join"] = "；";
            m["status.folder.dup"] = "该文件夹已经在壁纸源列表里";
            m["status.folder.added"] = "已添加壁纸源：{0}（点保存生效）";
            m["status.folder.pickfirst"] = "请先在列表中选中要删除的壁纸源";
            m["status.folder.empty"] = "壁纸源列表已经是空的";
            m["dialog.pickfolder"] = "选择一个壁纸图片文件夹";
            m["status.novalidfolder"] = "请先添加至少一个有效的图片文件夹";
            m["status.current"] = "当前壁纸: {0}（共 {1} 张）";
            m["status.current.prev"] = "当前壁纸: {0}（上一张）";
            m["status.manual.emptypool"] = "手动模式已开启，但勾选集合里没有可用图片（选择器 → 彻底关闭手动选择壁纸）";
            m["status.nopictures"] = "所有文件夹里都没有可用图片";
            m["status.cloud.preparing"] = "正在准备云端壁纸";
            m["status.cloud.offline"] = "当前离线，暂无可用壁纸";
            m["status.hidden.blocked"] = "此壁纸已隐藏，可在「已隐藏的壁纸」中恢复";
            m["status.applyfail"] = "壁纸设置失败: {0}";
            m["status.error"] = "出错: {0}";
            m["status.noprev"] = "没有更早的壁纸了（这是本次启动后的第一张）";
            m["status.prevtag"] = "（上一张）";
            m["status.prevfail"] = "壁纸回退失败: {0}";
            m["status.nextswitch"] = "下次切换: {0}";
            // Day tags for a switch that does not land today. A 24h interval
            // otherwise shows the same clock reading as "now", which reads as
            // a bug.
            m["time.tomorrow"] = "明天";
            m["time.dayafter"] = "后天";
            m["time.indays"] = "{0} 天后";
            m["status.paused"] = "轮换已暂停";
            m["status.rotate.paused"] = "已暂停轮换";
            m["status.rotate.resumed"] = "轮换已恢复";

            m["tray.next"] = "下一张壁纸";
            m["tray.prev"] = "上一张壁纸";
            m["tray.pause"] = "暂停轮换";
            m["tray.resume"] = "继续轮换";
            m["tray.manual"] = "手动壁纸选择…";
            m["tray.open"] = "打开设置";
            m["tray.exit"] = "退出";
            m["tray.exit.confirm"] = "有未保存的设置更改，退出前要保存吗？";
            m["balloon.stillrunning"] = "程序仍在后台运行，右键托盘图标可暂停 / 退出";
            m["balloon.manual.on"] = "已启用手动壁纸选择（勾选 {0} 张参与切换）";
            m["balloon.manual.off"] = "已关闭手动壁纸选择，恢复全部壁纸切换";

            m["picker.title"] = "手动壁纸选择 - WallpaperChanger v{0}";
            m["picker.all"] = "全选";
            m["picker.none"] = "全不选";
            m["picker.invert"] = "反选";
            m["picker.filter.hint"] = "筛选文件名（不区分大小写）…";
            m["picker.count"] = "已选 {0} / 共 {1}";
            m["picker.save"] = "保存";
            m["picker.saveclose"] = "保存并关闭";
            m["picker.disableall"] = "彻底关闭手动选择壁纸";
            m["picker.disableall.confirm"] = "手动壁纸选择功能已关闭，回到全部壁纸轮换模式，此窗口将关闭。";
            m["picker.close"] = "关闭";
            m["picker.scanning"] = "正在扫描图片…";
            m["picker.nofolders"] = "没有找到可用壁纸，请先在主窗口的壁纸源里添加图片文件夹";
            m["picker.nofiltermatch"] = "没有匹配的文件名";
            m["picker.saved.on"] = "已保存：手动壁纸选择已启用，切换范围为已勾选的 {0} 张壁纸";
            m["picker.saved.off"] = "已保存：没有勾选壁纸，手动壁纸选择已关闭（恢复全部壁纸切换）";
            m["picker.confirm.close"] = "有未保存的勾选更改，关闭前要保存吗？";
            m["picker.bottom.hint"] = "未勾选的壁纸不参与自动 / 手动切换；随机顺序开关不受影响，仍在勾选池内打乱";
            m["picker.bottom.localonly"] = "本功能只适用于启用状态的本地壁纸源。";
            m["picker.src.label"] = "壁纸源:";
            m["picker.src.all"] = "全部壁纸";
            m["picker.src.picked"] = "已选中的壁纸 ({0})";
            m["picker.src.one"] = "{0}（{1} 张）";
            m["picker.sort.label"] = "排序:";
            m["picker.sort.name"] = "文件名 A → Z";
            m["picker.sort.namedesc"] = "文件名 Z → A";
            m["picker.sort.newest"] = "修改时间 新 → 旧";
            m["picker.sort.oldest"] = "修改时间 旧 → 新";
            m["picker.sort.biggest"] = "文件大小 大 → 小";
            m["picker.sort.smallest"] = "文件大小 小 → 大";
            m["picker.sort.reading"] = "正在读取文件大小与修改时间…";
            m["picker.nosrcpick"] = "还没有勾选任何壁纸，切换到\"全部壁纸\"开始挑选";
            m["picker.caption"] = "手动壁纸选择";

            m["src.title"] = "壁纸源管理 - WallpaperChanger v{0}";
            m["src.caption"] = "壁纸源管理";
            m["src.col.state"] = "状态";
            m["src.col.name"] = "名称";
            m["src.col.path"] = "路径";
            m["src.col.count"] = "图片数量";
            m["src.state.on"] = "启用";
            m["src.state.off"] = "禁用";
            m["src.allon"] = "启用全部";
            m["src.alloff"] = "禁用全部";
            m["src.refresh"] = "刷新数量";
            m["src.noSource"] = "尚未添加任何壁纸源，点击「添加...」选择一个图片文件夹";
            m["src.hint"] = "勾选「状态」＝ 启用该源，取消勾选 ＝ 禁用（暂时移出轮换）。\r\n禁用只影响轮换，图片与已勾选记录都会保留，重新勾选即恢复；数量递归统计子文件夹，只计支持的壁纸格式。";
            m["src.count.pending"] = "…";
            m["src.count.unavailable"] = "不可用";
            m["src.saved"] = "已保存：{0} 个壁纸源（启用 {1} / 禁用 {2}）";
            m["src.confirm.close"] = "有未保存的壁纸源更改，关闭前要保存吗？";

            m["nav.overview"] = "概览";
            m["nav.sources"] = "壁纸源";
            m["nav.rotate"] = "轮换";
            m["nav.general"] = "常规";
            m["nav.displays"] = "显示器配置";
            m["disp.page.note"] = "主界面预览只显示主显示器；这里显示每台显示器的当前壁纸。";
            m["disp.preview.title"] = "显示器预览";
            m["disp.policy.title"] = "多显示器轮换";
            m["disp.policy.note"] = "决定一次切换时，壁纸如何分配给各个显示器。";
            m["disp.mode.cap"] = "壁纸分配";
            m["disp.mode.shared"] = "所有显示器共用一张";
            m["disp.mode.independent"] = "每台显示器独立";
            m["disp.update.cap"] = "更新方式";
            m["disp.update.together"] = "同时更新";
            m["disp.update.sequential"] = "依次更新";
            m["disp.note.shared"] = "共用一张壁纸时，一次写入会覆盖所有显示器，不能逐台更新。";
            m["disp.note.independent"] = "每台显示器独立选图；图片足够时，同一轮不会重复。";
            m["disp.note.sequential"] = "每点一次「下一张」（或定时触发）只更新下一台显示器，按顺序循环；其他显示器保持不变。";
            m["disp.note.span"] = "跨区（Span）样式只能让所有显示器共用一张壁纸，请先在概览中更改壁纸样式。";
            m["disp.span.forced"] = "跨区样式需要所有显示器共用一张壁纸，已切回共用模式。";
            m["disp.disabled.hint"] = "只有一个可用显示器，此设置无效";
            m["disp.label.primary"] = "显示器 {0} · 主显示器";
            m["disp.label.secondary"] = "显示器 {0}";
            m["disp.primary"] = "主显示器";
            m["disp.card.meta"] = "{0}×{1}";
            m["disp.bind.title"] = "壁纸源";
            m["disp.bind.all"] = "壁纸源：全部源";
            m["disp.bind.count"] = "壁纸源：{0} 个源";
            m["disp.bind.sharedhint"] = "共用模式所有屏用同一个池；切到每台显示器独立才能按屏绑定壁纸源。";
            m["disp.bind.form.title"] = "{0} · 壁纸源";
            m["disp.bind.form.note"] = "勾选这块屏使用的壁纸源：本地文件夹连同子文件夹一起算，云壁纸源按订阅下载到缓存后参与轮换；一个都不勾 = 跟随全局，使用全部已启用的源。";
            m["disp.bind.cloud.desc"] = "云端壁纸源";
            m["disp.bind.form.done"] = "完成";
            m["disp.bind.empty"] = "还没有已启用的壁纸源，请先到壁纸源页添加并启用。";
            m["status.displays.updated"] = "已更新 {0} 台显示器";
            m["status.displays.partial"] = "已更新 {0}/{1} 台显示器，其余失败";
            m["status.displays.prev"] = "已回退 {0} 台显示器";
            m["status.displays.fail"] = "显示器壁纸设置失败";
            m["rail.rotating"] = "轮换中";
            m["rail.paused"] = "已暂停";
            m["rail.paused.hint"] = "不会自动切换";
            m["rail.next"] = "距下次切换";
            m["rail.pause"] = "暂停轮换";
            m["rail.resume"] = "继续轮换";
            m["sb.current"] = "当前壁纸：{0}（共 {1} 张）";
            m["sb.manual"] = "手动模式 · {0} 张";
            m["sb.all"] = "全部图片";
            m["sb.dirty"] = "有未保存的更改";
            m["win.min"] = "最小化";
            m["win.max"] = "最大化";
            m["win.restore"] = "还原";
            m["win.close"] = "关闭";
            m["app.name"] = "WallpaperChanger";
            m["a11y.nav"] = "页面导航";
            m["a11y.rotation"] = "自动轮换";
            m["a11y.hotkey.next"] = "下一张壁纸快捷键";
            m["a11y.hotkey.prev"] = "上一张壁纸快捷键";
            m["a11y.picker.grid"] = "壁纸网格";
            m["win.help"] = "帮助";
            m["ov.now.showing"] = "正在显示";
            m["ov.next"] = "下一张壁纸";
            m["ov.prev"] = "上一张";
            m["ov.path"] = "文件路径";
            m["ov.fact.pool"] = "参与轮换";
            m["ov.fact.total"] = "扫描到图片";
            m["ov.fact.mode"] = "切换模式";
            m["ov.mode.manual"] = "手动选择";
            m["ov.mode.all"] = "全部源";
            m["ov.source"] = "来源";
            m["ov.kbd.compact"] = "{0} 下一张 · {1} 上一张";
            m["rail.click.pause"] = "点击暂停";
            m["rail.click.resume"] = "点击继续";
            m["sb.autosaved"] = "更改自动保存";
            m["src.add.folder"] = "添加文件夹";
            m["src.row.open"] = "打开";
            m["src.row.remove"] = "移除";
            m["src.row.edit"] = "编辑";
            m["src.row.count"] = "{0} 张";
            m["rot.next.at"] = "下次切换 {0}";
            m["gen.light"] = "浅色";
            m["gen.dark"] = "深色";
            m["gen.open.folder"] = "打开所在文件夹";

            m["ov.strip.style"] = "壁纸样式";
            m["ov.strip.interval"] = "切换间隔";
            m["ov.strip.order"] = "图片顺序";
            m["ov.strip.adjust"] = "调整 →";
            m["ov.preview.none"] = "未设置壁纸";
            m["ov.order.random"] = "随机";
            m["ov.order.newest"] = "最新修改优先";
            m["ov.order.oldest"] = "最旧修改优先";
            m["hist.title"] = "切换历史";
            m["hist.note"] = "本次启动后的浏览轨迹。深色为已看过的，浅色为按「下一张」可恢复的。";
            m["hist.cur"] = "正在显示";
            m["hist.seen"] = "已看过";
            m["hist.undoable"] = "可恢复";
            m["hist.back"] = "回到这张";
            m["hist.unknown.src"] = "未知来源";
            m["hist.empty"] = "本次启动还没有切换过壁纸。";
            m["hist.recent"] = "只显示最近的 {0} 张壁纸";
            m["rot.style.note"] = "缩略图示意图片在屏幕上的铺放方式。";
            m["rot.interval.note"] = "定时到点会重新扫描源目录并挑一张新壁纸。";
            m["rot.order.note"] = "随机为洗牌后不重复播放；按修改时间则从最新（或最旧）的一张开始依次切换。";
            m["rot.hotkeys.title"] = "全局快捷键";
            m["rot.hotkeys.note"] = "点击按键框后按下组合键即可重新绑定，主键盘与小键盘均支持。";
            m["rot.hk.note.next"] = "切换后立即生效";
            m["rot.hk.note.prev"] = "按本次会话历史逐级回退";
            m["gen.startup.title"] = "开机自动启动";
            m["gen.startup.note"] = "登录 Windows 后自动运行本程序；再次启动只是把已有窗口唤到前台。";
            m["gen.startup.minimize"] = "启动时候立刻缩小到托盘";
            m["gen.startup.minimize.note"] = "开机自启动时直接留在托盘、不弹出主窗口。";
            m["gen.appearance"] = "外观";
            m["gen.appearance.note"] = "浅色 / 深色即时生效，所有窗口与托盘菜单一起跟随。";
            m["gen.language.title"] = "界面语言";
            m["gen.language.note"] = "语言属于即时生效项，点选即写入配置，无需点保存。";
            m["gen.aspect.title"] = "屏幕比例感知";
            m["gen.aspect.note"] = "按屏幕方向挑图：竖屏挑竖图，横屏挑横图。";
            m["gen.aspect.tip"] = "开启后，竖屏会优先挑竖版图，横屏优先挑横版图；找不到合适比例时照常切换，不弹窗不报错。";
            m["gen.colormode.title"] = "色彩作息";
            m["gen.colormode.note"] = "总开关。打开后按色彩偏好挑图，子项在下方展开。";
            m["gen.colorslide.title"] = "色彩滑行";
            m["gen.colorslide.note"] = "自动换图时优先挑和当前壁纸色调接近的图；手动切换不受限制。";
            m["gen.rhythm.title"] = "昼夜节律";
            m["gen.rhythm.note"] = "按当前时段挑图：白天偏好亮图，傍晚偏好暖图，夜间避开高亮图。";
            m["gen.night.title"] = "夜间压暗";
            m["gen.night.note"] = "夜间把壁纸压暗并略偏暖再显示；只改用于显示的副本，记录和预览仍是原图。";
            m["gen.rhythm.tip"] = "按本地时间分三段：白天 07:00–17:00 偏好亮图，傍晚 17:00–21:00 偏好暖图，夜间 21:00–07:00 避开高亮图。只在自动轮换且随机顺序时生效，手动切换不受影响。";
            m["gen.night.tip"] = "21:00–07:00 生效：显示用的壁纸会压暗并略偏暖。压暗后的图只写进应用自己的缓存目录，不会在壁纸图库里生成副本；历史记录和预览仍是原图。";
            m["gen.config.title"] = "配置与日志";
            m["gen.about.line"] = "WallpaperChanger {0} · MIT 许可 · 支持 {1}";
            m["update.title"] = "软件更新";
            m["update.note"] = "从 GitHub 上的固定版本清单检查新版本；安装版校验大小与 SHA-256 后静默升级。";
            m["update.auto"] = "启动时自动检查更新";
            m["update.check"] = "检查更新";
            m["update.current"] = "当前版本 v{0}";
            m["update.install"] = "立即更新";
            m["update.cancel"] = "取消下载";
            m["update.retry"] = "重试";
            m["update.openpage"] = "打开下载页";
            m["update.popup.title"] = "发现新版本 v{0}";
            m["update.popup.current"] = "当前版本 v{0}";
            m["update.popup.notes"] = "更新内容";
            m["update.popup.nonotes"] = "本次发布没有填写更新说明。";
            m["update.popup.portable"] = "便携版请打开下载页手动安装。";
            m["update.popup.noverify"] = "版本清单缺少安装包校验信息，已拒绝自动下载；请打开下载页手动安装。";
            m["update.popup.later"] = "稍后";
            m["update.popup.skip"] = "跳过此版本";
            m["update.status.idle"] = "当前版本 v{0}，点「检查更新」查看是否有新版本。";
            m["update.status.checking"] = "正在检查更新…（当前 v{0}）";
            m["update.status.uptodate"] = "当前版本 v{0}，已是最新版本。";
            m["update.status.available"] = "发现新版本 v{0}（当前 v{1}）。";
            m["update.status.available.portable"] = "发现新版本 v{0}（当前 v{1}）；便携版请打开下载页手动安装。";
            m["update.status.downloading"] = "正在下载更新… {0}%（{1} / {2} MB）";
            m["update.status.downloading.nolen"] = "正在下载更新… {0}%（已下载 {1} MB）";
            m["update.status.launching"] = "下载完成，正在启动安装程序…";
            m["update.status.failed"] = "更新失败：{0}";
            m["update.notice.available"] = "发现新版本 v{0}，可在「常规」页更新。";
            m["update.notice.uptodate"] = "已是最新版本。";
            m["update.notice.downloading"] = "正在下载更新…";
            m["update.notice.cancelled"] = "已取消下载。";
            m["update.notice.skipped"] = "已跳过 v{0}，之后有新版本时会再提醒。";
            m["src.summary"] = "共 {0} 个源 · 启用 {1} · 禁用 {2} · 合计 {3} 张";
            m["src.page.note"] = "多个文件夹的图片合并进同一个轮换池，可逐个启用或暂时禁用。";
            m["src.list.title"] = "源列表";
            m["src.empty"] = "还没有壁纸源，点右上角「添加文件夹」开始。";
            m["src.manage"] = "管理壁纸源";
            m["src.manual"] = "手动挑选壁纸";
            m["src.manual.badge.on"] = "已启用 · {0} 张";
            m["src.manual.badge.off"] = "已关闭";
            m["rot.page.note"] = "决定壁纸怎么铺、多久换一次、按什么顺序挑。";
            m["rot.keycap.capture"] = "按下组合键…";
            m["ov.kbd.hint"] = "随时随地按 {0} 下一张 · {1} 上一张";
            m["gen.page.note"] = "启动行为、界面语言与外观。";

            m["src.subscribe"] = "订阅壁纸源";
            m["cloud.cache.title"] = "云壁纸缓存";
            m["cloud.cache.used"] = "已用 {0} / {1}";
            m["cloud.cache.ready"] = "已就绪 {0} 张";
            m["cloud.cache.clear"] = "清理缓存";
            m["cloud.cache.confirm.title"] = "清理云壁纸缓存？";
            m["cloud.cache.confirm.body"] = "将删除约 {0} 的已下载云壁纸。订阅保留，联网后会重新下载；当前屏幕上的壁纸不会消失。";
            m["cloud.cache.cleared"] = "已清理云壁纸缓存";
            m["cloud.status.paused"] = "已暂停";
            m["cloud.status.fetching"] = "正在准备云端壁纸";
            m["cloud.status.ready"] = "已就绪";
            m["cloud.status.offline.cached"] = "离线，使用已缓存";
            m["cloud.status.offline.empty"] = "网络暂时不可用，稍后重试";
            m["cloud.status.rate.wallhaven"] = "Wallhaven 正在限流，稍后自动重试";
            m["cloud.status.rate.generic"] = "请求过于频繁，稍后自动重试";
            m["cloud.status.invalidkey"] = "API Key 无效 · 点此修改";
            m["cloud.status.empty"] = "没有找到合格图片 · 点此修改";
            m["cloud.status.cachefull"] = "缓存已满 · 请清理缓存";
            m["cloud.source.commons"] = "Wikimedia Commons";
            m["cloud.source.wallhaven"] = "Wallhaven";
            m["cloud.form.title"] = "订阅壁纸源";
            m["cloud.form.hint"] = "勾选想看的标签和壁纸源，保存后自动下载并参与轮换。";
            m["cloud.form.commons.desc"] = "自由许可的摄影与艺术作品 · 会显示作者和许可";
            m["cloud.form.wallhaven.desc"] = "高分辨率壁纸社区 · 仅取 SFW 公开内容";
            m["cloud.form.cancel"] = "取消";
            m["cloud.form.submit"] = "保存订阅配置";
            m["cloud.form.official"] = "访问官网";
            m["cloud.form.tags"] = "启用的标签";
            m["cloud.form.tags.note"] = "可多选，至少选一个；多个标签会一起推荐。";
            m["cloud.form.sources"] = "启用的壁纸源";
            m["cloud.form.sources.note"] = "勾选的图源会一起更新并轮换；点名称可打开官网。";
            m["cloud.form.tags.required"] = "请至少选择一个标签";
            m["cloud.form.sources.required"] = "请至少选择一个壁纸源";
            m["cloud.tag.popular"] = "热门";
            m["cloud.tag.nature"] = "自然风景";
            m["cloud.tag.animals"] = "动物";
            m["cloud.tag.astronomy"] = "天文";
            m["cloud.tag.architecture"] = "建筑";
            m["cloud.tag.city"] = "城市";
            m["cloud.tag.ocean"] = "海洋";
            m["cloud.tag.flowers"] = "花卉";

            m["gen.reset.title"] = "重置设置";
            m["gen.reset.note"] = "把常规选项恢复为默认值；壁纸源、手动勾选、云订阅、快捷键、开机启动和显示器绑定都会保留。";
            m["gen.reset.diff"] = "当前有 {0} 项与默认不同";
            m["gen.reset.same"] = "所有设置都是默认值";
            m["gen.reset.all"] = "全部重置为默认值";
            m["gen.reset.confirm.title"] = "重置 {0} 项设置？";
            m["gen.reset.confirm.intro"] = "以下设置会恢复默认值：{0}";
            m["gen.reset.confirm.more"] = "以及另外 {0} 项";
            m["gen.reset.confirm.keep"] = "壁纸源、手动勾选、云订阅、快捷键、开机启动与显示器绑定保持不变。";
            m["gen.reset.confirm.backup"] = "先导出备份";
            m["gen.reset.confirm.ok"] = "重置";
            m["gen.reset.confirm.cancel"] = "取消";
            m["gen.reset.done"] = "已重置 {0} 项设置";
            m["gen.reset.undo"] = "撤销";
            m["gen.reset.tip"] = "将“{0}”重置为默认值";
            m["gen.reset.menu"] = "重置为默认值：{0}";
            m["gen.reset.backup.done"] = "已导出备份：{0}";
            m["gen.reset.backup.fail"] = "备份失败：{0}";
            m["gen.reset.words.on"] = "开";
            m["gen.reset.words.off"] = "关";

            m["help.title"] = "使用帮助";
            m["help.sub"] = "左选章节，右看正文；设置改完记得点状态栏的「保存」。";
            m["help.toc"] = "章节";
            m["help.gotit"] = "知道了";

            m["nav.scenes"] = "场景";
            m["scene.page.note"] = "保存一组配置快照，可从托盘菜单或自动触发切换。";
            m["scene.new"] = "新建场景";
            m["scene.list.title"] = "场景列表";
            m["scene.list.note"] = "共 {0} 个场景 · 当前：{1}";
            m["scene.default.name"] = "默认场景";
            m["scene.day.mon"] = "周一";
            m["scene.day.tue"] = "周二";
            m["scene.day.wed"] = "周三";
            m["scene.day.thu"] = "周四";
            m["scene.day.fri"] = "周五";
            m["scene.day.sat"] = "周六";
            m["scene.day.sun"] = "周日";
            m["scene.day.every"] = "每天";
            m["scene.day.weekdays"] = "工作日";
            m["scene.day.weekend"] = "周末";
            m["scene.desc.time"] = "{0} {1}–{2}";
            m["scene.desc.foreground"] = "前台程序 {0}";
            m["scene.desc.power"] = "{0}";
            m["scene.power.ac"] = "接通电源";
            m["scene.power.battery"] = "使用电池";
            m["scene.trigger.manual"] = "手动切换";
            m["scene.trigger.auto1"] = "自动：{0}";
            m["scene.trigger.autoN"] = "自动：{0}";
            m["scene.combine.or.raw"] = " 或 ";
            m["scene.combine.and.raw"] = " 且 ";
            m["scene.time.range"] = "{0} {1}–{2}";
            m["scene.err.name.empty"] = "请输入场景名称";
            m["scene.err.name.long"] = "场景名称不能超过 {0} 个字符";
            m["scene.err.name.chars"] = "场景名称不能包含控制字符";
            m["scene.err.name.reserved"] = "该名称是默认场景的保留名称，请换一个";
            m["scene.err.name.dup"] = "已有同名场景「{0}」";
            m["scene.err.cond.invalid"] = "触发条件无效";
            m["scene.err.cond.time.days"] = "时间段条件至少选择一天";
            m["scene.err.cond.time.format"] = "时间段格式应为 HH:mm";
            m["scene.err.cond.time.same"] = "开始与结束时间不能相同（全天请选 00:00–23:59，跨午夜请设成结束早于开始）";
            m["scene.err.cond.exe"] = "前台程序应填写带 .exe 的程序名";
            m["scene.err.cond.power"] = "电源状态只能是接通电源或使用电池";
            m["scene.err.cond.type"] = "未知的触发条件类型";
            m["scene.err.cond.combine"] = "条件组合方式无效";
            m["scene.err.cond.toomany"] = "最多只能添加 {0} 条触发条件";
            m["scene.err.cond.self.exe"] = "条件互相矛盾：不能同时要求前台运行 {0} 和 {1}";
            m["scene.err.cond.self.power"] = "条件互相矛盾：「{0}」与「{1}」不能同时成立";
            m["scene.err.cond.self.time"] = "条件互相矛盾：时间段「{0}」与「{1}」没有重叠时间";
            m["scene.err.cond.quote"] = "条件「{0}」";
            m["scene.err.branch.quote"] = "「{0}」";
            m["scene.err.conflict.time"] = "与场景「{0}」冲突：时间段「{1}」与「{2}」在 {3} 重叠。";
            m["scene.err.conflict.exe"] = "与场景「{0}」冲突：两边都可能在前台运行 {1} 时触发。";
            m["scene.err.conflict.power"] = "与场景「{0}」冲突：两边都可能在「{1}」时触发。";
            m["scene.err.conflict.any"] = "与场景「{0}」冲突：本场景的『满足任一条件』中{1}与对方场景{2}可同时成立。";
            m["scene.err.conflict.generic"] = "与场景「{0}」冲突：{1}与对方场景{2}可同时成立。";
            m["scene.err.no.source"] = "至少启用一个壁纸源";
            m["scene.err.save"] = "场景保存失败：无法写入 scenes.json";
            m["scene.badge.default"] = "默认";
            m["scene.badge.current"] = "当前";
            m["scene.badge.drift"] = "在应用该场景设置之后你又修改了其他设置";
            m["scene.badge.warn"] = "有提醒";
            m["scene.row.menu"] = "场景操作菜单";
            m["scene.menu.activate"] = "激活此场景";
            m["scene.menu.activate.currentHint"] = "重新应用此场景设置，覆盖当前修改";
            m["scene.menu.duplicate"] = "复制";
            m["scene.menu.edit"] = "编辑";
            m["scene.menu.delete"] = "删除";
            m["scene.duplicate.base"] = "新场景";
            m["scene.duplicate.counter"] = "（{0}）";
            m["scene.status.duplicated"] = "已复制为「{0}」";
            m["scene.menu.delete.defaultHint"] = "默认场景不支持删除";
            m["scene.actions"] = "更多操作：{0}";
            m["scene.detail.sources"] = "壁纸源";
            m["scene.detail.style"] = "壁纸样式";
            m["scene.detail.interval"] = "切换间隔";
            m["scene.detail.order"] = "图片顺序";
            m["scene.detail.aspect"] = "屏幕比例感知";
            m["scene.detail.color"] = "色彩作息";
            m["scene.detail.display"] = "显示器";
            m["scene.detail.triggers"] = "自动触发";
            m["scene.detail.noSources"] = "未启用任何壁纸源";
            m["scene.detail.sources.count"] = "启用 {0} 个 / 共 {1} 个";
            m["scene.detail.bind.count"] = "显示器 {0} → {1} 个源";
            m["scene.detail.bind.follow"] = "显示器 {0} → 跟随全局";
            m["scene.detail.bind.disconnected"] = "另有 {0} 条未连接绑定保留";
            m["scene.detail.bind.fallback"] = "部分显示器绑定源不可用，按跟随全局";
            m["scene.warn.missingSources"] = "{0} 个引用的壁纸源已不存在";
            m["scene.warn.noSource"] = "快照中没有可用壁纸源";
            m["scene.form.new"] = "新建场景";
            m["scene.form.editTitle"] = "编辑场景";
            m["scene.form.name"] = "名称";
            m["scene.form.name.placeholder"] = "例如：深夜工作";
            m["scene.form.name.note"] = "必填，最多 40 个字符，不能与已有场景重名";
            m["scene.form.name.count"] = "{0}/{1}";
            m["scene.form.triggers.note"] = "满足条件时自动切换到本场景；多条条件可设为「且」或「或」。";
            m["scene.form.snapshot.note"] = "切换到此场景时应用的壁纸设置。";
            m["scene.form.display.note"] = "切换到此场景时的多显示器行为。";
            m["scene.form.snapshot"] = "壁纸设置";
            m["scene.form.fillCurrent"] = "从当前设置填入";
            m["scene.form.sources"] = "壁纸源启用";
            m["scene.form.noSources"] = "尚未添加壁纸源";
            m["scene.form.style"] = "壁纸样式";
            m["scene.form.interval"] = "切换间隔";
            m["scene.form.order"] = "图片顺序";
            m["scene.form.aspect"] = "屏幕比例感知";
            m["scene.form.color"] = "色彩作息";
            m["scene.form.colorMode"] = "启用色彩作息";
            m["scene.form.colorSlide"] = "色彩滑行";
            m["scene.form.colorRhythm"] = "昼夜节律";
            m["scene.form.colorDim"] = "夜间压暗";
            m["scene.form.display"] = "显示器配置";
            m["scene.form.display.bindAll"] = "壁纸源：全部源";
            m["scene.form.display.boundN"] = "壁纸源：{0} 个源";
            m["scene.form.display.locked"] = "共用模式所有屏用同一个池";
            m["scene.form.display.single"] = "当前 1 台显示器，运行期按共用/同时生效，接入第二台后恢复";
            m["scene.form.display.span"] = "跨区样式强制共用与同时更新";
            m["scene.form.display.disconnected"] = "另有 {0} 台未连接显示器的绑定随快照保留";
            m["scene.form.display.bindDisabled"] = "{0} 个绑定源未启用，应用后按跟随全局池处理";
            m["scene.form.triggers"] = "自动触发条件";
            m["scene.form.defaultNoTriggers"] = "默认场景不设自动触发条件，无自动场景命中时回到这里";
            m["scene.form.triggers.empty"] = "未设置自动触发时，只能从托盘菜单手动切换。";
            m["scene.form.addCondition"] = "添加条件";
            m["scene.form.cond.time"] = "时间段";
            m["scene.form.cond.foreground"] = "前台程序";
            m["scene.form.cond.power"] = "电源状态";
            m["scene.form.cond.remove"] = "删除条件";
            m["scene.form.cond.limit"] = "最多 8 条条件";
            m["scene.form.cond.oneEach"] = "每种条件类型只能添加一个";
            m["scene.form.cond.oneTime"] = "每个场景只能添加一个时间段条件";
            m["scene.form.time.start"] = "开始";
            m["scene.form.time.end"] = "结束";
            m["scene.form.time.nextDay"] = "次日";
            m["scene.form.exe.refresh"] = "刷新";
            m["scene.form.exe.hint"] = "按前台窗口判定；后台运行不算。UWP 应用可能显示为 ApplicationFrameHost.exe。";
            m["scene.form.exe.pick"] = "选择程序";
            m["scene.form.exe.empty"] = "当前没有可选的前台程序";
            m["scene.form.combine.all"] = "满足全部条件（且）";
            m["scene.form.combine.any"] = "满足任一条件（或）";
            m["scene.form.combine.allHint"] = "所有条件同时成立时才触发";
            m["scene.form.combine.anyHint"] = "任一条件成立就触发";
            m["scene.form.combine.cap"] = "条件组合";
            m["scene.form.cancel"] = "取消";
            m["scene.form.save"] = "保存";
            m["scene.form.close"] = "关闭";
            m["edit.undo"] = "撤销";
            m["edit.cut"] = "剪切";
            m["edit.copy"] = "复制";
            m["edit.paste"] = "粘贴";
            m["edit.selectAll"] = "全选";
            m["scene.form.errMore"] = "另有 {0} 处";
            m["scene.form.subtitle"] = "保存一套壁纸设置，可手动切换或按条件自动应用";
            m["scene.form.sources.count"] = "{0}/{1} 已选";
            m["scene.form.display.mode"] = "显示模式";
            m["scene.form.display.update"] = "更新方式";
            m["scene.form.display.indepHint"] = "每台显示器使用各自绑定的来源；未单独绑定的显示器使用上方已启用的来源。";
            m["scene.form.time.hour"] = "时";
            m["scene.form.time.min"] = "分";
            m["scene.delete.title"] = "删除场景";
            m["scene.delete.body"] = "确定删除场景「{0}」？删除后无法恢复；若它是当前场景，将切回默认场景并应用默认快照；触发条件一并删除。";
            m["scene.delete.confirm"] = "删除";
            m["scene.status.applied"] = "已切换到场景：{0}";
            return m;
        }

        // ================= English =================
        private static Dictionary<string, string> BuildEn()
        {
            Dictionary<string, string> m = new Dictionary<string, string>();
            m["tray.tip"] = "WallpaperChanger - wallpaper rotator";

            m["main.source.group"] = "Wallpaper sources";
            m["main.source.add"] = "Add...";
            m["main.source.remove"] = "Remove selected";
            m["main.source.manage"] = "Manage sources";
            m["main.source.summary.none"] = "No wallpaper source yet - click the button above to add one";
            m["main.source.summary"] = "{0} sources · {1} enabled · {2} disabled";
            m["main.source.all.on"] = "All sources are enabled";
            m["main.manual.btn"] = "Manual wallpaper selection: off";
            m["main.manual.btn.on"] = "Manual wallpaper selection: {0} selected";
            m["main.settings.group"] = "Rotation settings";
            m["main.other.group"] = "Other settings";
            m["main.settings.style"] = "Style:";
            m["main.settings.interval"] = "Interval:";
            m["main.settings.random"] = "Random order";
            m["main.settings.next"] = "Next:";
            m["main.settings.prev"] = "Previous:";
            m["main.settings.autostart"] = "Start with Windows (shortcut in Startup folder)";
            m["main.settings.language"] = "语言/Language:";
            m["main.btn.next"] = "Next wallpaper";
            m["main.btn.prev"] = "Previous wallpaper";
            m["main.btn.save"] = "Save settings";
            m["main.btn.help"] = "Help";
            m["main.theme.tip"] = "Toggle theme";
            m["main.hotkey.none"] = "No hotkey";

            m["status.saved"] = "Settings saved";
            m["status.savefail"] = "Save failed: the config folder is not writable, nothing was stored";
            m["status.nothingnext"] = "That is the only wallpaper in the pool, there is no next one";
            m["status.busy"] = "A wallpaper switch is already running, please wait...";
            m["update.err.timeout"] = "Timed out connecting to GitHub";
            m["update.err.http"] = "Update manifest request failed (HTTP {0})";
            m["update.err.manifest"] = "Update manifest is not valid";
            m["update.err.missing"] = "Update manifest has no version";
            m["update.err.nourl"] = "Update manifest has no installer download URL";
            m["update.err.nodigest"] = "Update manifest has no installer SHA-256";
            m["update.err.nosize"] = "Update manifest has no valid installer size";
            m["update.err.size"] = "Installer size mismatch (manifest {0} bytes, received {1} bytes)";
            m["update.err.hash"] = "Installer SHA-256 verification failed";
            m["hotkey.err.same"] = "Previous hotkey cannot match Next (both Ctrl+{0})";
            m["hotkey.err.next"] = "Could not register the Next hotkey Ctrl+{0} (another program may be using it)";
            m["hotkey.err.prev"] = "Could not register the Previous hotkey Ctrl+{0} (another program may be using it)";
            m["hotkey.err.join"] = "; ";
            m["status.folder.dup"] = "This folder is already in the source list";
            m["status.folder.added"] = "Added wallpaper source: {0} (save to apply)";
            m["status.folder.pickfirst"] = "Select a source in the list first";
            m["status.folder.empty"] = "The source list is already empty";
            m["dialog.pickfolder"] = "Choose a wallpaper picture folder";
            m["status.novalidfolder"] = "Add at least one valid picture folder first";
            m["status.current"] = "Current: {0} ({1} total)";
            m["status.current.prev"] = "Current: {0} (previous)";
            m["status.manual.emptypool"] = "Manual mode is on but no checked image is available (picker -> \"Turn off manual selection\")";
            m["status.nopictures"] = "No usable images found in any folder";
            m["status.cloud.preparing"] = "Preparing cloud wallpaper";
            m["status.cloud.offline"] = "Offline, no wallpaper available yet";
            m["status.hidden.blocked"] = "This wallpaper is hidden. Restore it in Hidden wallpapers.";
            m["status.applyfail"] = "Failed to set wallpaper: {0}";
            m["status.error"] = "Error: {0}";
            m["status.noprev"] = "No earlier wallpaper (this is the first one since startup)";
            m["status.prevtag"] = " (previous)";
            m["status.prevfail"] = "Failed to step back: {0}";
            m["status.nextswitch"] = "Next switch: {0}";
            m["time.tomorrow"] = "tomorrow";
            m["time.dayafter"] = "in 2 days";
            m["time.indays"] = "in {0} days";
            m["status.paused"] = "Rotation paused";
            m["status.rotate.paused"] = "Rotation paused";
            m["status.rotate.resumed"] = "Rotation resumed";

            m["tray.next"] = "Next wallpaper";
            m["tray.prev"] = "Previous wallpaper";
            m["tray.pause"] = "Pause rotation";
            m["tray.resume"] = "Resume rotation";
            m["tray.manual"] = "Manual wallpaper selection...";
            m["tray.open"] = "Open settings";
            m["tray.exit"] = "Exit";
            m["tray.exit.confirm"] = "There are unsaved setting changes. Save before exiting?";
            m["balloon.stillrunning"] = "Still running in the background. Right-click the tray icon to pause or exit.";
            m["balloon.manual.on"] = "Manual selection enabled ({0} checked wallpapers in rotation)";
            m["balloon.manual.off"] = "Manual selection disabled - all wallpapers rotate again";

            m["picker.title"] = "Manual wallpaper selection - WallpaperChanger v{0}";
            m["picker.all"] = "All";
            m["picker.none"] = "None";
            m["picker.invert"] = "Invert";
            m["picker.filter.hint"] = "Filter by file name (case-insensitive)...";
            m["picker.count"] = "{0} of {1} checked";
            m["picker.save"] = "Save";
            m["picker.saveclose"] = "Save and close";
            m["picker.disableall"] = "Turn off manual selection";
            m["picker.disableall.confirm"] = "Manual wallpaper selection is now off. Rotation returns to the full wallpaper pool and this window will close.";
            m["picker.close"] = "Close";
            m["picker.scanning"] = "Scanning images...";
            m["picker.nofolders"] = "No wallpapers found. Add a picture folder in the main window first";
            m["picker.nofiltermatch"] = "No file name matches the filter";
            m["picker.saved.on"] = "Saved: manual selection enabled, rotation limited to {0} checked wallpapers";
            m["picker.saved.off"] = "Saved: no wallpapers checked, manual selection off (all wallpapers rotate)";
            m["picker.confirm.close"] = "There are unsaved changes. Save before closing?";
            m["picker.bottom.hint"] = "Unchecked wallpapers never rotate; the random-order option keeps working inside the checked set";
            m["picker.bottom.localonly"] = "This feature only applies to enabled local wallpaper sources.";
            m["picker.src.label"] = "Source:";
            m["picker.src.all"] = "All wallpapers";
            m["picker.src.picked"] = "Checked wallpapers ({0})";
            m["picker.src.one"] = "{0} ({1})";
            m["picker.sort.label"] = "Sort:";
            m["picker.sort.name"] = "File name A → Z";
            m["picker.sort.namedesc"] = "File name Z → A";
            m["picker.sort.newest"] = "Modified newest first";
            m["picker.sort.oldest"] = "Modified oldest first";
            m["picker.sort.biggest"] = "Size largest first";
            m["picker.sort.smallest"] = "Size smallest first";
            m["picker.sort.reading"] = "Reading file sizes and dates...";
            m["picker.nosrcpick"] = "Nothing is checked yet - switch to \"All wallpapers\" to start picking";
            m["picker.caption"] = "Manual wallpaper selection";

            m["src.title"] = "Wallpaper sources - WallpaperChanger v{0}";
            m["src.caption"] = "Wallpaper sources";
            m["src.col.state"] = "State";
            m["src.col.name"] = "Name";
            m["src.col.path"] = "Path";
            m["src.col.count"] = "Wallpapers";
            m["src.state.on"] = "Enabled";
            m["src.state.off"] = "Disabled";
            m["src.allon"] = "Enable all";
            m["src.alloff"] = "Disable all";
            m["src.refresh"] = "Recount";
            m["src.noSource"] = "No wallpaper source yet - click \"Add...\" to pick a picture folder";
            m["src.hint"] = "Tick \"State\" to enable a source, untick to disable it (temporarily removed from rotation).\r\nDisabling only pauses its contribution: the files and their checked wallpapers are kept, and re-ticking restores everything. Counts are recursive and cover supported wallpaper formats only.";
            m["src.count.pending"] = "...";
            m["src.count.unavailable"] = "Unavailable";
            m["src.saved"] = "Saved: {0} sources (enabled {1} / disabled {2})";
            m["src.confirm.close"] = "There are unsaved source changes. Save before closing?";

            m["nav.overview"] = "Overview";
            m["nav.sources"] = "Sources";
            m["nav.rotate"] = "Rotation";
            m["nav.general"] = "General";
            m["nav.displays"] = "Display setup";
            m["disp.page.note"] = "The overview preview shows the primary display; this page shows what each display is currently showing.";
            m["disp.preview.title"] = "Display previews";
            m["disp.policy.title"] = "Multi-display rotation";
            m["disp.policy.note"] = "Choose how each switch assigns wallpapers across displays.";
            m["disp.mode.cap"] = "Wallpaper assignment";
            m["disp.mode.shared"] = "Same wallpaper for all";
            m["disp.mode.independent"] = "Separate wallpaper per display";
            m["disp.update.cap"] = "Update order";
            m["disp.update.together"] = "Update together";
            m["disp.update.sequential"] = "Update one by one";
            m["disp.note.shared"] = "With a shared wallpaper, one write covers every display, so they cannot update one by one.";
            m["disp.note.independent"] = "Each display gets its own pick; while enough images exist, no image repeats in one round.";
            m["disp.note.sequential"] = "Each Next press (or timer tick) updates only the next display in turn, cycling through all displays; the others stay as they are.";
            m["disp.note.span"] = "The Span style requires every display to share one wallpaper. Change the style on the overview first.";
            m["disp.span.forced"] = "Span style shares one wallpaper across all displays; switched back to shared mode.";
            m["disp.disabled.hint"] = "Only one usable display was found; this setting has no effect.";
            m["disp.label.primary"] = "Display {0} · Primary";
            m["disp.label.secondary"] = "Display {0}";
            m["disp.primary"] = "Primary";
            m["disp.card.meta"] = "{0}×{1}";
            m["disp.bind.title"] = "Wallpaper sources";
            m["disp.bind.all"] = "Sources: all";
            m["disp.bind.count"] = "Sources: {0}";
            m["disp.bind.sharedhint"] = "In shared mode every display uses the same pool; switch to separate wallpaper per display to bind sources per display.";
            m["disp.bind.form.title"] = "{0} · wallpaper sources";
            m["disp.bind.form.note"] = "Tick the sources this display draws from: a local folder includes its whole tree, and a cloud source joins once its subscribed pictures are cached. Tick none to follow the global pool of every enabled source.";
            m["disp.bind.cloud.desc"] = "Cloud wallpaper source";
            m["disp.bind.form.done"] = "Done";
            m["disp.bind.empty"] = "No enabled wallpaper source yet. Add and enable one on the Sources page first.";
            m["status.displays.updated"] = "Updated {0} displays";
            m["status.displays.partial"] = "Updated {0}/{1} displays; the rest failed";
            m["status.displays.prev"] = "Stepped {0} displays back";
            m["status.displays.fail"] = "Failed to update the displays";
            m["rail.rotating"] = "Rotating";
            m["rail.paused"] = "Paused";
            m["rail.paused.hint"] = "No automatic switching";
            m["rail.next"] = "Next change in";
            m["rail.pause"] = "Pause rotation";
            m["rail.resume"] = "Resume rotation";
            m["sb.current"] = "Current: {0} ({1} total)";
            m["sb.manual"] = "Manual mode · {0}";
            m["sb.all"] = "All wallpapers";
            m["sb.dirty"] = "Unsaved changes";
            m["win.min"] = "Minimize";
            m["win.max"] = "Maximize";
            m["win.restore"] = "Restore";
            m["win.close"] = "Close";
            m["app.name"] = "WallpaperChanger";
            m["a11y.nav"] = "Navigation";
            m["a11y.rotation"] = "Automatic rotation";
            m["a11y.hotkey.next"] = "Next wallpaper hotkey";
            m["a11y.hotkey.prev"] = "Previous wallpaper hotkey";
            m["a11y.picker.grid"] = "Wallpaper grid";
            m["win.help"] = "Help";
            m["ov.now.showing"] = "Now showing";
            m["ov.next"] = "Next wallpaper";
            m["ov.prev"] = "Previous";
            m["ov.path"] = "File path";
            m["ov.fact.pool"] = "In rotation";
            m["ov.fact.total"] = "Images scanned";
            m["ov.fact.mode"] = "Mode";
            m["ov.mode.manual"] = "Manual pick";
            m["ov.mode.all"] = "All sources";
            m["ov.source"] = "From";
            m["ov.kbd.compact"] = "{0} next · {1} previous";
            m["rail.click.pause"] = "Click to pause";
            m["rail.click.resume"] = "Click to resume";
            m["sb.autosaved"] = "Changes save automatically";
            m["src.add.folder"] = "Add folder";
            m["src.row.open"] = "Open";
            m["src.row.remove"] = "Remove";
            m["src.row.edit"] = "Edit";
            m["src.row.count"] = "{0} images";
            m["rot.next.at"] = "Next change {0}";
            m["gen.light"] = "Light";
            m["gen.dark"] = "Dark";
            m["gen.open.folder"] = "Open containing folder";

            m["ov.strip.style"] = "Style";
            m["ov.strip.interval"] = "Interval";
            m["ov.strip.order"] = "Order";
            m["ov.strip.adjust"] = "Adjust →";
            m["ov.preview.none"] = "No wallpaper set";
            m["ov.order.random"] = "Random";
            m["ov.order.newest"] = "Newest first";
            m["ov.order.oldest"] = "Oldest first";
            m["hist.title"] = "Switch history";
            m["hist.note"] = "Where you have been this session. Dimmed rows were seen already, brighter rows can be restored with Next.";
            m["hist.cur"] = "Now showing";
            m["hist.seen"] = "Seen";
            m["hist.undoable"] = "Restorable";
            m["hist.back"] = "Back to this";
            m["hist.unknown.src"] = "Unknown source";
            m["hist.empty"] = "No wallpaper has been switched yet this session.";
            m["hist.recent"] = "Showing the last {0} wallpapers only";
            m["rot.style.note"] = "The thumbnail shows how the image is laid out on screen.";
            m["rot.interval.note"] = "When the timer fires the sources are rescanned and a new wallpaper is picked.";
            m["rot.order.note"] = "Random shuffles and plays without repeats; by time it walks from the newest (or oldest) file onward.";
            m["rot.hotkeys.title"] = "Global hotkeys";
            m["rot.hotkeys.note"] = "Click a key box and press a combination to rebind it. Top-row and numpad keys both work.";
            m["rot.hk.note.next"] = "Takes effect immediately";
            m["rot.hk.note.prev"] = "Steps back through this session";
            m["gen.startup.title"] = "Start with Windows";
            m["gen.startup.note"] = "Runs automatically when you sign in to Windows; launching it again just brings the window forward.";
            m["gen.startup.minimize"] = "Minimize to tray immediately on startup";
            m["gen.startup.minimize.note"] = "When Windows launches the app, stay in the tray instead of opening the window.";
            m["gen.appearance"] = "Appearance";
            m["gen.appearance.note"] = "Light / dark applies instantly, and every window and the tray menu follow.";
            m["gen.language.title"] = "Interface language";
            m["gen.language.note"] = "Language changes apply instantly and are written to the config, no save needed.";
            m["gen.aspect.title"] = "Match screen shape";
            m["gen.aspect.note"] = "Picks by screen orientation: portrait screens get portrait pictures, landscape screens get landscape ones.";
            m["gen.aspect.tip"] = "When on, a portrait screen prefers portrait pictures and a landscape screen prefers landscape ones; if none fits, it switches as usual without a popup or error.";
            m["gen.colormode.title"] = "Colour rhythm";
            m["gen.colormode.note"] = "Master switch. When on, pictures are chosen by colour preference; its options appear below.";
            m["gen.colorslide.title"] = "Colour slide";
            m["gen.colorslide.note"] = "Automatic switches prefer a tone close to the current one; manual ones are not limited.";
            m["gen.rhythm.title"] = "Day-night rhythm";
            m["gen.rhythm.note"] = "Picks by time of day: brighter pictures in the day, warmer ones in the evening, dim ones at night.";
            m["gen.night.title"] = "Night dimming";
            m["gen.night.note"] = "At night the shown copy is darker and slightly warmer; records keep the original.";
            m["gen.rhythm.tip"] = "Local time picks the window: 07:00–17:00 prefers bright pictures, 17:00–21:00 prefers warm ones, 21:00–07:00 avoids bright ones. Only automatic rotation in random order; manual switches are not affected.";
            m["gen.night.tip"] = "Active 21:00–07:00: the shown wallpaper is darkened and slightly warmed. The dimmed copy goes only to the app's own cache folder, never into your wallpaper library; history and previews keep the original.";
            m["gen.config.title"] = "Config & logs";
            m["gen.about.line"] = "WallpaperChanger {0} · MIT licence · supports {1}";
            m["update.title"] = "Software update";
            m["update.note"] = "Reads the static release manifest on GitHub; an installed copy verifies size and SHA-256, then upgrades silently.";
            m["update.auto"] = "Check for updates at startup";
            m["update.check"] = "Check";
            m["update.current"] = "Version v{0}";
            m["update.install"] = "Install update";
            m["update.cancel"] = "Cancel";
            m["update.retry"] = "Retry";
            m["update.openpage"] = "Download page";
            m["update.popup.title"] = "New version v{0} is available";
            m["update.popup.current"] = "Current version v{0}";
            m["update.popup.notes"] = "What's new";
            m["update.popup.nonotes"] = "This release has no changelog.";
            m["update.popup.portable"] = "This portable copy should open the download page and install manually.";
            m["update.popup.noverify"] = "The manifest has no verification info for the installer, so automatic download was refused; open the download page to install manually.";
            m["update.popup.later"] = "Later";
            m["update.popup.skip"] = "Skip this version";
            m["update.status.idle"] = "Version v{0}. Press Check to look for a newer release.";
            m["update.status.checking"] = "Checking for updates... (v{0})";
            m["update.status.uptodate"] = "Version v{0} is up to date.";
            m["update.status.available"] = "Version v{0} is available (you have v{1}).";
            m["update.status.available.portable"] = "Version v{0} is available (you have v{1}); portable copies download it from the release page.";
            m["update.status.downloading"] = "Downloading update... {0}% ({1} / {2} MB)";
            m["update.status.downloading.nolen"] = "Downloading update... {0}% ({1} MB so far)";
            m["update.status.launching"] = "Download verified; starting the installer...";
            m["update.status.failed"] = "Update failed: {0}";
            m["update.notice.available"] = "Version v{0} is available - update it on the General page.";
            m["update.notice.uptodate"] = "You are on the latest version.";
            m["update.notice.downloading"] = "Downloading the update...";
            m["update.notice.cancelled"] = "Download cancelled.";
            m["update.notice.skipped"] = "Skipped v{0}; a newer version will prompt again.";
            m["src.summary"] = "{0} sources · {1} on · {2} off · {3} images";
            m["src.page.note"] = "Images from several folders merge into one rotation pool; enable or disable each one.";
            m["src.list.title"] = "Source list";
            m["src.empty"] = "No wallpaper source yet - start with \"Add folder\" in the top right.";
            m["src.manage"] = "Manage sources";
            m["src.manual"] = "Pick wallpapers";
            m["src.manual.badge.on"] = "On · {0} wallpapers";
            m["src.manual.badge.off"] = "Off";
            m["rot.page.note"] = "How wallpapers are laid out, how often they change, and in what order they are picked.";
            m["rot.keycap.capture"] = "Press a combination...";
            m["ov.kbd.hint"] = "Press {0} anywhere for next · {1} for previous";
            m["gen.page.note"] = "Startup behaviour, interface language and appearance.";

            m["src.subscribe"] = "Subscribe to source";
            m["cloud.cache.title"] = "Cloud wallpaper cache";
            m["cloud.cache.used"] = "Used {0} / {1}";
            m["cloud.cache.ready"] = "{0} ready";
            m["cloud.cache.clear"] = "Clear cache";
            m["cloud.cache.confirm.title"] = "Clear cloud wallpaper cache?";
            m["cloud.cache.confirm.body"] = "About {0} of downloaded cloud wallpapers will be deleted. Subscriptions stay and will download again when online; the wallpaper on screen now will not disappear.";
            m["cloud.cache.cleared"] = "Cloud wallpaper cache cleared";
            m["cloud.status.paused"] = "Paused";
            m["cloud.status.fetching"] = "Preparing cloud wallpapers";
            m["cloud.status.ready"] = "Ready";
            m["cloud.status.offline.cached"] = "Offline, using cached images";
            m["cloud.status.offline.empty"] = "Network unavailable, retrying later";
            m["cloud.status.rate.wallhaven"] = "Wallhaven is rate limiting; retrying automatically";
            m["cloud.status.rate.generic"] = "Too many requests; retrying automatically";
            m["cloud.status.invalidkey"] = "Invalid API key · Click to edit";
            m["cloud.status.empty"] = "No qualified images found · Click to edit";
            m["cloud.status.cachefull"] = "Cache is full · Clear cache";
            m["cloud.source.commons"] = "Wikimedia Commons";
            m["cloud.source.wallhaven"] = "Wallhaven";
            m["cloud.form.title"] = "Subscribe to wallpaper sources";
            m["cloud.form.hint"] = "Pick the tags and sources you want; saving downloads and rotates them automatically.";
            m["cloud.form.commons.desc"] = "Freely licensed photography and artwork · Shows author and license";
            m["cloud.form.wallhaven.desc"] = "High-resolution wallpaper community · Public SFW feed only";
            m["cloud.form.cancel"] = "Cancel";
            m["cloud.form.submit"] = "Save subscription";
            m["cloud.form.official"] = "Official site";
            m["cloud.form.tags"] = "Enabled tags";
            m["cloud.form.tags.note"] = "Pick at least one; multiple tags are suggested together.";
            m["cloud.form.sources"] = "Enabled wallpaper sources";
            m["cloud.form.sources.note"] = "Checked sources update and rotate together; click a name to open its official site.";
            m["cloud.form.tags.required"] = "Choose at least one tag";
            m["cloud.form.sources.required"] = "Choose at least one wallpaper source";
            m["cloud.tag.popular"] = "Popular";
            m["cloud.tag.nature"] = "Nature & landscape";
            m["cloud.tag.animals"] = "Animals";
            m["cloud.tag.astronomy"] = "Astronomy";
            m["cloud.tag.architecture"] = "Architecture";
            m["cloud.tag.city"] = "City";
            m["cloud.tag.ocean"] = "Ocean";
            m["cloud.tag.flowers"] = "Flowers";

            m["gen.reset.title"] = "Reset settings";
            m["gen.reset.note"] = "Restores General options to their defaults. Wallpaper sources, manual picks, cloud subscriptions, hotkeys, startup and display bindings stay as they are.";
            m["gen.reset.diff"] = "{0} settings differ from their defaults";
            m["gen.reset.same"] = "All settings are at their defaults";
            m["gen.reset.all"] = "Reset all to defaults";
            m["gen.reset.confirm.title"] = "Reset {0} settings?";
            m["gen.reset.confirm.intro"] = "These settings will return to their defaults: {0}";
            m["gen.reset.confirm.more"] = "and {0} more";
            m["gen.reset.confirm.keep"] = "Wallpaper sources, manual picks, cloud subscriptions, hotkeys, startup and display bindings are kept.";
            m["gen.reset.confirm.backup"] = "Export a backup first";
            m["gen.reset.confirm.ok"] = "Reset";
            m["gen.reset.confirm.cancel"] = "Cancel";
            m["gen.reset.done"] = "Reset {0} settings";
            m["gen.reset.undo"] = "Undo";
            m["gen.reset.tip"] = "Reset “{0}” to its default";
            m["gen.reset.menu"] = "Reset to default: {0}";
            m["gen.reset.backup.done"] = "Backup saved: {0}";
            m["gen.reset.backup.fail"] = "Backup failed: {0}";
            m["gen.reset.words.on"] = "On";
            m["gen.reset.words.off"] = "Off";

            m["help.title"] = "Help";
            m["help.sub"] = "Pick a section on the left, read it on the right; remember to press Save in the status bar.";
            m["help.toc"] = "Sections";
            m["help.gotit"] = "OK";

            m["nav.scenes"] = "Scenes";
            m["scene.page.note"] = "Save configuration snapshots and switch between them from the tray menu or automatically.";
            m["scene.new"] = "New scene";
            m["scene.list.title"] = "Scenes";
            m["scene.list.note"] = "{0} scenes · Current: {1}";
            m["scene.default.name"] = "Default";
            m["scene.day.mon"] = "Mon";
            m["scene.day.tue"] = "Tue";
            m["scene.day.wed"] = "Wed";
            m["scene.day.thu"] = "Thu";
            m["scene.day.fri"] = "Fri";
            m["scene.day.sat"] = "Sat";
            m["scene.day.sun"] = "Sun";
            m["scene.day.every"] = "Every day";
            m["scene.day.weekdays"] = "Weekdays";
            m["scene.day.weekend"] = "Weekend";
            m["scene.desc.time"] = "{0} {1}–{2}";
            m["scene.desc.foreground"] = "Foreground app {0}";
            m["scene.desc.power"] = "{0}";
            m["scene.power.ac"] = "Plugged in";
            m["scene.power.battery"] = "On battery";
            m["scene.trigger.manual"] = "Manual only";
            m["scene.trigger.auto1"] = "Auto: {0}";
            m["scene.trigger.autoN"] = "Auto: {0}";
            m["scene.combine.or.raw"] = " or ";
            m["scene.combine.and.raw"] = " and ";
            m["scene.time.range"] = "{0} {1}–{2}";
            m["scene.err.name.empty"] = "Enter a scene name";
            m["scene.err.name.long"] = "Scene name must be at most {0} characters";
            m["scene.err.name.chars"] = "Scene name must not contain control characters";
            m["scene.err.name.reserved"] = "That name is reserved for the default scene";
            m["scene.err.name.dup"] = "A scene named \"{0}\" already exists";
            m["scene.err.cond.invalid"] = "Invalid trigger condition";
            m["scene.err.cond.time.days"] = "Pick at least one day for a time condition";
            m["scene.err.cond.time.format"] = "Time must be in HH:mm format";
            m["scene.err.cond.time.same"] = "Start and end cannot be the same (use 00:00–23:59 for all day, or end before start for overnight)";
            m["scene.err.cond.exe"] = "The foreground program must be a file name ending in .exe";
            m["scene.err.cond.power"] = "Power state must be plugged in or on battery";
            m["scene.err.cond.type"] = "Unknown trigger condition type";
            m["scene.err.cond.combine"] = "Invalid condition combine mode";
            m["scene.err.cond.toomany"] = "At most {0} trigger conditions are allowed";
            m["scene.err.cond.self.exe"] = "Conditions contradict each other: the foreground app cannot be both {0} and {1}";
            m["scene.err.cond.self.power"] = "Conditions contradict each other: \"{0}\" and \"{1}\" cannot both hold";
            m["scene.err.cond.self.time"] = "Conditions contradict each other: time ranges \"{0}\" and \"{1}\" do not overlap";
            m["scene.err.cond.quote"] = "condition \"{0}\"";
            m["scene.err.branch.quote"] = "\"{0}\"";
            m["scene.err.conflict.time"] = "Conflicts with scene \"{0}\": \"{1}\" and \"{2}\" overlap at {3}.";
            m["scene.err.conflict.exe"] = "Conflicts with scene \"{0}\": both may trigger while {1} is in the foreground.";
            m["scene.err.conflict.power"] = "Conflicts with scene \"{0}\": both may trigger while \"{1}\".";
            m["scene.err.conflict.any"] = "Conflicts with scene \"{0}\": {1} from this scene's any-of group can hold together with {2}.";
            m["scene.err.conflict.generic"] = "Conflicts with scene \"{0}\": {1} can hold together with {2}.";
            m["scene.err.no.source"] = "Enable at least one wallpaper source";
            m["scene.err.save"] = "Could not save scenes: failed to write scenes.json";
            m["scene.badge.default"] = "Default";
            m["scene.badge.current"] = "Current";
            m["scene.badge.drift"] = "You changed other settings after this scene was applied";
            m["scene.badge.warn"] = "Warning";
            m["scene.row.menu"] = "Scene actions";
            m["scene.menu.activate"] = "Activate scene";
            m["scene.menu.activate.currentHint"] = "Re-apply this scene's settings and overwrite current changes";
            m["scene.menu.duplicate"] = "Duplicate";
            m["scene.menu.edit"] = "Edit";
            m["scene.menu.delete"] = "Delete";
            m["scene.duplicate.base"] = "New scene";
            m["scene.duplicate.counter"] = " ({0})";
            m["scene.status.duplicated"] = "Duplicated as \"{0}\"";
            m["scene.menu.delete.defaultHint"] = "The default scene can't be deleted";
            m["scene.actions"] = "More actions: {0}";
            m["scene.detail.sources"] = "Sources";
            m["scene.detail.style"] = "Wallpaper style";
            m["scene.detail.interval"] = "Interval";
            m["scene.detail.order"] = "Order";
            m["scene.detail.aspect"] = "Screen orientation fit";
            m["scene.detail.color"] = "Colour rhythm";
            m["scene.detail.display"] = "Displays";
            m["scene.detail.triggers"] = "Auto trigger";
            m["scene.detail.noSources"] = "No wallpaper source enabled";
            m["scene.detail.sources.count"] = "{0} enabled / {1} total";
            m["scene.detail.bind.count"] = "Display {0} → {1} source(s)";
            m["scene.detail.bind.follow"] = "Display {0} → global pool";
            m["scene.detail.bind.disconnected"] = "{0} disconnected binding(s) kept";
            m["scene.detail.bind.fallback"] = "Some bound sources are unavailable; falling back to the global pool";
            m["scene.warn.missingSources"] = "{0} referenced wallpaper source(s) no longer exist";
            m["scene.warn.noSource"] = "Snapshot has no usable wallpaper source";
            m["scene.form.new"] = "New scene";
            m["scene.form.editTitle"] = "Edit scene";
            m["scene.form.name"] = "Name";
            m["scene.form.name.placeholder"] = "e.g. Late-night work";
            m["scene.form.name.note"] = "Required, at most 40 characters, unique among scenes";
            m["scene.form.name.count"] = "{0}/{1}";
            m["scene.form.triggers.note"] = "Switches to this scene automatically when the conditions match; several conditions can combine with AND or OR.";
            m["scene.form.snapshot.note"] = "Wallpaper settings applied when this scene is active.";
            m["scene.form.display.note"] = "Multi-display behaviour when this scene is applied.";
            m["scene.form.snapshot"] = "Wallpaper settings";
            m["scene.form.fillCurrent"] = "Fill from current settings";
            m["scene.form.sources"] = "Enabled sources";
            m["scene.form.noSources"] = "No wallpaper source added yet";
            m["scene.form.style"] = "Wallpaper style";
            m["scene.form.interval"] = "Interval";
            m["scene.form.order"] = "Order";
            m["scene.form.aspect"] = "Screen orientation fit";
            m["scene.form.color"] = "Colour rhythm";
            m["scene.form.colorMode"] = "Enable colour rhythm";
            m["scene.form.colorSlide"] = "Colour slide";
            m["scene.form.colorRhythm"] = "Day/night rhythm";
            m["scene.form.colorDim"] = "Night dimming";
            m["scene.form.display"] = "Displays";
            m["scene.form.display.bindAll"] = "Sources: all";
            m["scene.form.display.boundN"] = "Sources: {0}";
            m["scene.form.display.locked"] = "Shared mode uses one pool for every display";
            m["scene.form.display.single"] = "1 display now: runs as shared/together until a second display is connected";
            m["scene.form.display.span"] = "Span style forces shared mode and simultaneous updates";
            m["scene.form.display.disconnected"] = "{0} disconnected display binding(s) are kept with this snapshot";
            m["scene.form.display.bindDisabled"] = "{0} bound source(s) are not enabled; they fall back to the global pool";
            m["scene.form.triggers"] = "Auto triggers";
            m["scene.form.defaultNoTriggers"] = "The default scene has no auto triggers; it is where things return when no auto scene matches";
            m["scene.form.triggers.empty"] = "Without auto triggers this scene can only be switched from the tray menu.";
            m["scene.form.addCondition"] = "Add condition";
            m["scene.form.cond.time"] = "Time range";
            m["scene.form.cond.foreground"] = "Foreground app";
            m["scene.form.cond.power"] = "Power state";
            m["scene.form.cond.remove"] = "Remove condition";
            m["scene.form.cond.limit"] = "Up to 8 conditions";
            m["scene.form.cond.oneEach"] = "Only one condition of each type is allowed";
            m["scene.form.cond.oneTime"] = "A scene can have only one time range condition";
            m["scene.form.time.start"] = "Start";
            m["scene.form.time.end"] = "End";
            m["scene.form.time.nextDay"] = "Next day";
            m["scene.form.exe.refresh"] = "Refresh";
            m["scene.form.exe.hint"] = "Matched by the foreground window; background apps do not count. UWP apps may show as ApplicationFrameHost.exe.";
            m["scene.form.exe.pick"] = "Choose app";
            m["scene.form.exe.empty"] = "No selectable foreground app right now";
            m["scene.form.combine.all"] = "All conditions (AND)";
            m["scene.form.combine.any"] = "Any condition (OR)";
            m["scene.form.combine.allHint"] = "Triggers only when every condition holds at once";
            m["scene.form.combine.anyHint"] = "Triggers when any one condition holds";
            m["scene.form.combine.cap"] = "Combine";
            m["scene.form.cancel"] = "Cancel";
            m["scene.form.save"] = "Save";
            m["scene.form.close"] = "Close";
            m["edit.undo"] = "Undo";
            m["edit.cut"] = "Cut";
            m["edit.copy"] = "Copy";
            m["edit.paste"] = "Paste";
            m["edit.selectAll"] = "Select all";
            m["scene.form.errMore"] = "and {0} more";
            m["scene.form.subtitle"] = "Save a wallpaper setup to apply manually or by trigger";
            m["scene.form.sources.count"] = "{0} of {1} selected";
            m["scene.form.display.mode"] = "Display mode";
            m["scene.form.display.update"] = "Update mode";
            m["scene.form.display.indepHint"] = "Each display uses its bound sources; displays without a binding use the enabled sources above.";
            m["scene.form.time.hour"] = "Hour";
            m["scene.form.time.min"] = "Minute";
            m["scene.delete.title"] = "Delete scene";
            m["scene.delete.body"] = "Delete scene \"{0}\"? This cannot be undone. If it is the current scene, the app switches back to the default scene and applies its snapshot. Its triggers are removed too.";
            m["scene.delete.confirm"] = "Delete";
            m["scene.status.applied"] = "Switched to scene: {0}";
            return m;
        }

        // ================= Japanese =================
        private static Dictionary<string, string> BuildJa()
        {
            Dictionary<string, string> m = new Dictionary<string, string>();
            m["tray.tip"] = "WallpaperChanger - 壁紙ローテーター";

            m["main.source.group"] = "壁紙ソース";
            m["main.source.add"] = "追加...";
            m["main.source.remove"] = "選択を削除";
            m["main.source.manage"] = "壁紙ソース管理";
            m["main.source.summary.none"] = "壁紙ソースがまだありません。上のボタンから追加してください";
            m["main.source.summary"] = "ソース {0} 件 · 有効 {1} · 無効 {2}";
            m["main.source.all.on"] = "すべてのソースが有効です";
            m["main.manual.btn"] = "手動壁紙選択：オフ";
            m["main.manual.btn.on"] = "手動壁紙選択：{0} 枚を選択中";
            m["main.settings.group"] = "ローテーション設定";
            m["main.other.group"] = "その他の設定";
            m["main.settings.style"] = "表示スタイル:";
            m["main.settings.interval"] = "切り替え間隔:";
            m["main.settings.random"] = "ランダム順序";
            m["main.settings.next"] = "次へ:";
            m["main.settings.prev"] = "前へ:";
            m["main.settings.autostart"] = "Windows 起動時に自動開始（スタートアップのショートカット）";
            m["main.settings.language"] = "语言/Language:";
            m["main.btn.next"] = "次の壁紙";
            m["main.btn.prev"] = "前の壁紙";
            m["main.btn.save"] = "設定を保存";
            m["main.btn.help"] = "ヘルプ";
            m["main.theme.tip"] = "テーマ切り替え";
            m["main.hotkey.none"] = "ホットキーなし";

            m["status.saved"] = "設定を保存しました";
            m["status.savefail"] = "保存に失敗: 設定フォルダーに書き込めません";
            m["status.nothingnext"] = "プールにはこの1枚しかないため、次に切り替えられません";
            m["status.busy"] = "壁紙を切り替えています。しばらくお待ちください…";
            m["update.err.timeout"] = "GitHub への接続がタイムアウトしました";
            m["update.err.http"] = "バージョン マニフェストの取得に失敗しました（HTTP {0}）";
            m["update.err.manifest"] = "バージョン マニフェストの形式が無効です";
            m["update.err.missing"] = "バージョン マニフェストにバージョン番号がありません";
            m["update.err.nourl"] = "バージョン マニフェストにインストーラーのダウンロード URL がありません";
            m["update.err.nodigest"] = "バージョン マニフェストにインストーラーの SHA-256 がありません";
            m["update.err.nosize"] = "バージョン マニフェストに有効なインストーラーサイズがありません";
            m["update.err.size"] = "インストーラーのサイズが一致しません（マニフェスト {0} バイト、実際 {1} バイト）";
            m["update.err.hash"] = "インストーラーの SHA-256 検証に失敗しました";
            m["hotkey.err.same"] = "前の壁紙のショートカットは次と同じにできません（どちらも Ctrl+{0}）";
            m["hotkey.err.next"] = "次の壁紙のショートカット Ctrl+{0} を登録できませんでした（他のプログラムが使用中の可能性があります）";
            m["hotkey.err.prev"] = "前の壁紙のショートカット Ctrl+{0} を登録できませんでした（他のプログラムが使用中の可能性があります）";
            m["hotkey.err.join"] = "；";
            m["status.folder.dup"] = "このフォルダーはすでにソース一覧にあります";
            m["status.folder.added"] = "壁紙ソースを追加しました：{0}（保存で反映）";
            m["status.folder.pickfirst"] = "先にリストで削除するソースを選択してください";
            m["status.folder.empty"] = "ソース一覧はすでに空です";
            m["dialog.pickfolder"] = "壁紙画像のフォルダーを選択してください";
            m["status.novalidfolder"] = "有効な画像フォルダーを先に追加してください";
            m["status.current"] = "現在の壁紙: {0}（全 {1} 枚）";
            m["status.current.prev"] = "現在の壁紙: {0}（前の壁紙）";
            m["status.manual.emptypool"] = "手動モードが有効ですが、チェック済みの画像がありません（選択画面 → 「手動選択を完全にオフにする」）";
            m["status.nopictures"] = "どのフォルダーにも利用できる画像がありません";
            m["status.cloud.preparing"] = "クラウド壁紙を準備中";
            m["status.cloud.offline"] = "オフラインのため利用できる壁紙がありません";
            m["status.hidden.blocked"] = "この壁紙は非表示です。「非表示の壁紙」から復元できます。";
            m["status.applyfail"] = "壁紙の設定に失敗: {0}";
            m["status.error"] = "エラー: {0}";
            m["status.noprev"] = "これより前の壁紙はありません（起動後最初の1枚です）";
            m["status.prevtag"] = "（前の壁紙）";
            m["status.prevfail"] = "戻る処理に失敗: {0}";
            m["status.nextswitch"] = "次回の切り替え: {0}";
            m["time.tomorrow"] = "明日";
            m["time.dayafter"] = "明後日";
            m["time.indays"] = "{0} 日後";
            m["status.paused"] = "ローテーション停止中";
            m["status.rotate.paused"] = "ローテーションを停止しました";
            m["status.rotate.resumed"] = "ローテーションを再開しました";

            m["tray.next"] = "次の壁紙";
            m["tray.prev"] = "前の壁紙";
            m["tray.pause"] = "ローテーション一時停止";
            m["tray.resume"] = "ローテーション再開";
            m["tray.manual"] = "手動壁紙選択…";
            m["tray.open"] = "設定を開く";
            m["tray.exit"] = "終了";
            m["tray.exit.confirm"] = "未保存の設定変更があります。終了前に保存しますか？";
            m["balloon.stillrunning"] = "バックグラウンドで動作中です。トレイアイコンを右クリックで一時停止 / 終了できます";
            m["balloon.manual.on"] = "手動壁紙選択を有効にしました（{0} 枚が切り替え対象）";
            m["balloon.manual.off"] = "手動壁紙選択を無効にしました。すべての壁紙が対象になります";

            m["picker.title"] = "手動壁紙選択 - WallpaperChanger v{0}";
            m["picker.all"] = "全選択";
            m["picker.none"] = "全解除";
            m["picker.invert"] = "反転";
            m["picker.filter.hint"] = "ファイル名で絞り込み（大文字小文字を区別しない）…";
            m["picker.count"] = "選択 {0} / 全 {1}";
            m["picker.save"] = "保存";
            m["picker.saveclose"] = "保存して閉じる";
            m["picker.disableall"] = "手動選択を完全にオフにする";
            m["picker.disableall.confirm"] = "手動壁紙選択をオフにしました。すべての壁紙のローテーションに戻ります。このウィンドウは閉じます。";
            m["picker.close"] = "閉じる";
            m["picker.scanning"] = "画像をスキャン中…";
            m["picker.nofolders"] = "利用できる壁紙がありません。先にメインウィンドウの壁紙ソースにフォルダーを追加してください";
            m["picker.nofiltermatch"] = "一致するファイル名がありません";
            m["picker.saved.on"] = "保存しました：手動壁紙選択が有効です。チェックした {0} 枚が切り替え対象です";
            m["picker.saved.off"] = "保存しました：壁紙がチェックされていないため、手動壁紙選択は無効です（すべての壁紙が対象）";
            m["picker.confirm.close"] = "未保存の変更があります。閉じる前に保存しますか？";
            m["picker.bottom.hint"] = "未チェックの壁紙は切り替え対象外です。ランダム順序の設定はそのまま動作します";
            m["picker.bottom.localonly"] = "この機能は有効なローカル壁紙ソースにのみ適用されます。";
            m["picker.src.label"] = "壁紙ソース:";
            m["picker.src.all"] = "すべての壁紙";
            m["picker.src.picked"] = "選択済みの壁紙 ({0})";
            m["picker.src.one"] = "{0}（{1} 枚）";
            m["picker.sort.label"] = "並び順:";
            m["picker.sort.name"] = "ファイル名 A → Z";
            m["picker.sort.namedesc"] = "ファイル名 Z → A";
            m["picker.sort.newest"] = "更新日時 新しい順";
            m["picker.sort.oldest"] = "更新日時 古い順";
            m["picker.sort.biggest"] = "ファイルサイズ 大きい順";
            m["picker.sort.smallest"] = "ファイルサイズ 小さい順";
            m["picker.sort.reading"] = "ファイルサイズと更新日時を読み込み中…";
            m["picker.nosrcpick"] = "まだ壁紙が選択されていません。「すべての壁紙」に切り替えて選んでください";
            m["picker.caption"] = "手動壁紙選択";

            m["src.title"] = "壁紙ソース管理 - WallpaperChanger v{0}";
            m["src.caption"] = "壁紙ソース管理";
            m["src.col.state"] = "状態";
            m["src.col.name"] = "名前";
            m["src.col.path"] = "パス";
            m["src.col.count"] = "壁紙数";
            m["src.state.on"] = "有効";
            m["src.state.off"] = "無効";
            m["src.allon"] = "すべて有効";
            m["src.alloff"] = "すべて無効";
            m["src.refresh"] = "数を再取得";
            m["src.noSource"] = "壁紙ソースがありません。「追加...」で画像フォルダーを選択してください";
            m["src.hint"] = "「状態」をチェック＝そのソースを有効、外す＝無効（一時的にローテーションから除外）。\r\n無効にしても画像とチェック済みの記録は保持され、再チェックで復元されます。枚数は再帰的に集計し、対応形式のみを数えます。";
            m["src.count.pending"] = "…";
            m["src.count.unavailable"] = "利用不可";
            m["src.saved"] = "保存しました：壁紙ソース {0} 件（有効 {1} / 無効 {2}）";
            m["src.confirm.close"] = "未保存の壁紙ソース変更があります。閉じる前に保存しますか？";

            m["nav.overview"] = "概要";
            m["nav.sources"] = "壁紙ソース";
            m["nav.rotate"] = "ローテーション";
            m["nav.general"] = "一般";
            m["nav.displays"] = "ディスプレイ設定";
            m["disp.page.note"] = "メイン画面のプレビューはプライマリディスプレイのみ表示します。ここでは各ディスプレイの現在の壁紙を表示します。";
            m["disp.preview.title"] = "ディスプレイのプレビュー";
            m["disp.policy.title"] = "マルチディスプレイの切り替え";
            m["disp.policy.note"] = "1 回の切り替えで、壁紙を各ディスプレイへどう割り当てるか選びます。";
            m["disp.mode.cap"] = "壁紙の割り当て";
            m["disp.mode.shared"] = "すべて同じ壁紙";
            m["disp.mode.independent"] = "ディスプレイごとに個別";
            m["disp.update.cap"] = "更新方法";
            m["disp.update.together"] = "同時に更新";
            m["disp.update.sequential"] = "順番に更新";
            m["disp.note.shared"] = "同じ壁紙を共有する場合、1 回の書き込みが全ディスプレイに適用されるため、個別更新はできません。";
            m["disp.note.independent"] = "ディスプレイごとに画像を選びます。画像が足りる場合は同じ回で重複しません。";
            m["disp.note.sequential"] = "「次の壁紙」（またはタイマー）ごとに、次の 1 台だけを順番に更新し、全体を巡回します。他のディスプレイは変わりません。";
            m["disp.note.span"] = "またぐ（Span）スタイルでは全ディスプレイが同じ壁紙を共有します。先に概要で壁紙スタイルを変更してください。";
            m["disp.span.forced"] = "またぐスタイルでは同じ壁紙を共有するため、共有モードへ戻しました。";
            m["disp.disabled.hint"] = "使用できるディスプレイが 1 台のみのため、この設定は無効です";
            m["disp.label.primary"] = "ディスプレイ {0} · プライマリ";
            m["disp.label.secondary"] = "ディスプレイ {0}";
            m["disp.primary"] = "プライマリ";
            m["disp.card.meta"] = "{0}×{1}";
            m["disp.bind.title"] = "壁紙ソース";
            m["disp.bind.all"] = "ソース：すべて";
            m["disp.bind.count"] = "ソース：{0} 件";
            m["disp.bind.sharedhint"] = "共有モードではすべての画面が同じプールを使います。画面ごとに個別の壁紙にすると画面ごとのソースを選べます。";
            m["disp.bind.form.title"] = "{0} · 壁紙ソース";
            m["disp.bind.form.note"] = "この画面で使うソースにチェックを入れます。ローカルフォルダはサブフォルダごと含まれ、クラウドソースは購読画像がキャッシュされると参加します。0 件なら全画面共通の全有効ソースを使います。";
            m["disp.bind.cloud.desc"] = "クラウド壁紙ソース";
            m["disp.bind.form.done"] = "完了";
            m["disp.bind.empty"] = "有効な壁紙ソースがありません。先にソースページで追加して有効にしてください。";
            m["status.displays.updated"] = "{0} 台のディスプレイを更新しました";
            m["status.displays.partial"] = "{0}/{1} 台のディスプレイを更新しました（残りは失敗）";
            m["status.displays.prev"] = "{0} 台のディスプレイを 1 つ戻しました";
            m["status.displays.fail"] = "ディスプレイの壁紙設定に失敗しました";
            m["rail.rotating"] = "切り替え中";
            m["rail.paused"] = "一時停止中";
            m["rail.paused.hint"] = "自動切り替えなし";
            m["rail.next"] = "次回切り替えまで";
            m["rail.pause"] = "ローテーションを停止";
            m["rail.resume"] = "ローテーションを再開";
            m["sb.current"] = "現在の壁紙：{0}（全 {1} 枚）";
            m["sb.manual"] = "手動モード · {0} 枚";
            m["sb.all"] = "すべての壁紙";
            m["sb.dirty"] = "未保存の変更があります";
            m["win.min"] = "最小化";
            m["win.max"] = "最大化";
            m["win.restore"] = "元に戻す";
            m["win.close"] = "閉じる";
            m["app.name"] = "WallpaperChanger";
            m["a11y.nav"] = "ページナビゲーション";
            m["a11y.rotation"] = "自動ローテーション";
            m["a11y.hotkey.next"] = "次の壁紙のホットキー";
            m["a11y.hotkey.prev"] = "前の壁紙のホットキー";
            m["a11y.picker.grid"] = "壁紙グリッド";
            m["win.help"] = "ヘルプ";
            m["ov.now.showing"] = "表示中";
            m["ov.next"] = "次の壁紙";
            m["ov.prev"] = "前へ";
            m["ov.path"] = "ファイルパス";
            // "ローテーション対象" measured 124px in the 74px fact column of the
            // overview card (which is sized to the widest of the three
            // languages). "対象枚数" says the same thing in 59px.
            m["ov.fact.pool"] = "対象枚数";
            m["ov.fact.total"] = "読み込み画像";
            m["ov.fact.mode"] = "切り替えモード";
            m["ov.mode.manual"] = "手動選択";
            m["ov.mode.all"] = "すべてのソース";
            m["ov.source"] = "ソース";
            m["ov.kbd.compact"] = "{0} 次へ · {1} 前へ";
            m["rail.click.pause"] = "クリックで一時停止";
            m["rail.click.resume"] = "クリックで再開";
            m["sb.autosaved"] = "変更は自動保存";
            m["src.add.folder"] = "フォルダーを追加";
            m["src.row.open"] = "開く";
            m["src.row.remove"] = "削除";
            m["src.row.edit"] = "編集";
            m["src.row.count"] = "{0} 枚";
            m["rot.next.at"] = "次回 {0}";
            m["gen.light"] = "ライト";
            m["gen.dark"] = "ダーク";
            m["gen.open.folder"] = "保存先を開く";

            m["ov.strip.style"] = "壁紙スタイル";
            m["ov.strip.interval"] = "切り替え間隔";
            m["ov.strip.order"] = "画像の順序";
            m["ov.strip.adjust"] = "調整 →";
            m["ov.preview.none"] = "壁紙が未設定です";
            m["ov.order.random"] = "ランダム";
            m["ov.order.newest"] = "新しい順";
            m["ov.order.oldest"] = "古い順";
            m["hist.title"] = "切り替え履歴";
            m["hist.note"] = "今回の起動後の履歴です。暗い行は閲覧済み、明るい行は「次の壁紙」で復元できます。";
            m["hist.cur"] = "表示中";
            m["hist.seen"] = "閲覧済み";
            m["hist.undoable"] = "復元可能";
            m["hist.back"] = "この画像へ";
            m["hist.unknown.src"] = "不明なソース";
            m["hist.empty"] = "今回の起動ではまだ壁紙を切り替えていません。";
            m["hist.recent"] = "直近 {0} 枚の壁紙のみ表示";
            m["rot.style.note"] = "サムネイルは画像の配置方法を示しています。";
            m["rot.interval.note"] = "タイマーが作動するとソースを再スキャンして新しい壁紙を選びます。";
            m["rot.order.note"] = "ランダムは重複なしでシャッフル再生、時刻順は新しい（または古い）ファイルから順に切り替えます。";
            m["rot.hotkeys.title"] = "グローバルホットキー";
            m["rot.hotkeys.note"] = "キー欄をクリックしてから組み合わせキーを押すと再割り当てできます。";
            m["rot.hk.note.next"] = "切り替え後すぐに反映されます";
            m["rot.hk.note.prev"] = "今回のセッション履歴を順に戻ります";
            m["gen.startup.title"] = "Windows 起動時に開始";
            m["gen.startup.note"] = "サインイン時に自動で起動します。もう一度起動すると既存のウィンドウを前面に出すだけです。";
            m["gen.startup.minimize"] = "起動時にすぐトレイへ最小化";
            m["gen.startup.minimize.note"] = "Windows の起動時に実行されたときは、ウィンドウを開かずトレイに常駐します。";
            m["gen.appearance"] = "外観";
            m["gen.appearance.note"] = "ライト / ダークは即時反映され、すべてのウィンドウとトレイメニューが追従します。";
            m["gen.language.title"] = "表示言語";
            m["gen.language.note"] = "言語は即時反映され、選択と同時に設定へ保存されます。";
            m["gen.aspect.title"] = "画面の向きに合わせる";
            m["gen.aspect.note"] = "画面の向きで選びます：縦画面は縦長、横画面は横長の画像を優先。";
            m["gen.aspect.tip"] = "オンにすると、縦画面では縦長の画像、横画面では横長の画像を優先して選びます。合う比率がないときは通常どおり切り替え、ダイアログもエラーも出しません。";
            m["gen.colormode.title"] = "カラーリズム";
            m["gen.colormode.note"] = "全体スイッチ。オンにすると色の好みで壁紙を選び、項目が下に表示されます。";
            m["gen.colorslide.title"] = "カラースライド";
            m["gen.colorslide.note"] = "自動切り替えでは今の壁紙に色が近い画像を優先します。";
            m["gen.rhythm.title"] = "昼夜リズム";
            m["gen.rhythm.note"] = "時間帯に合わせて選びます。昼は明るい画像、夕方は暖色、夜は明るすぎる画像を避けます。";
            m["gen.night.title"] = "夜間減光";
            m["gen.night.note"] = "夜は表示用のコピーだけを暗くやや暖色にします。";
            m["gen.rhythm.tip"] = "ローカル時刻で 3 つの時間帯に分けます。昼 07:00–17:00 は明るい画像、夕方 17:00–21:00 は暖色の画像、夜 21:00–07:00 は明るすぎる画像を避けます。自動切り替えのランダム順のみで、手動切り替えには影響しません。";
            m["gen.night.tip"] = "21:00–07:00 の間に有効：表示用の壁紙は暗く、やや暖色になります。減光後のコピーはアプリ専用のキャッシュにのみ書き込まれ、壁紙ライブラリには増えません。履歴とプレビューは元の画像のままです。";
            m["gen.config.title"] = "設定とログ";
            m["gen.about.line"] = "WallpaperChanger {0} · MIT ライセンス · 対応形式 {1}";
            m["update.title"] = "ソフトウェア更新";
            m["update.note"] = "GitHub 上の固定バージョンマニフェストで新しい版を確認します。インストール版はサイズと SHA-256 を検証してからサイレント更新します。";
            m["update.auto"] = "起動時に更新を確認";
            m["update.check"] = "更新を確認";
            m["update.current"] = "現在のバージョン v{0}";
            m["update.install"] = "今すぐ更新";
            m["update.cancel"] = "キャンセル";
            m["update.retry"] = "再試行";
            m["update.openpage"] = "ダウンロードページ";
            m["update.popup.title"] = "新しいバージョン v{0} があります";
            m["update.popup.current"] = "現在のバージョン v{0}";
            m["update.popup.notes"] = "更新内容";
            m["update.popup.nonotes"] = "このリリースには更新説明がありません。";
            m["update.popup.portable"] = "ポータブル版はダウンロードページを開いて手動でインストールしてください。";
            m["update.popup.noverify"] = "バージョン マニフェストにインストーラーの検証情報がないため、自動ダウンロードを拒否しました。ダウンロードページから手動でインストールしてください。";
            m["update.popup.later"] = "後で";
            m["update.popup.skip"] = "このバージョンをスキップ";
            m["update.status.idle"] = "現在のバージョン v{0}。「更新を確認」で新しいリリースを探します。";
            m["update.status.checking"] = "更新を確認しています…（現在 v{0}）";
            m["update.status.uptodate"] = "現在のバージョン v{0} は最新です。";
            m["update.status.available"] = "新しいバージョン v{0} があります（現在 v{1}）。";
            m["update.status.available.portable"] = "新しいバージョン v{0} があります（現在 v{1}）。ポータブル版はダウンロードページから手動で更新してください。";
            m["update.status.downloading"] = "更新をダウンロード中… {0}%（{1} / {2} MB）";
            m["update.status.downloading.nolen"] = "更新をダウンロード中… {0}%（{1} MB 完了）";
            m["update.status.launching"] = "ダウンロードを検証しました。インストーラーを起動しています…";
            m["update.status.failed"] = "更新に失敗しました：{0}";
            m["update.notice.available"] = "新しいバージョン v{0} があります。「一般」ページから更新できます。";
            m["update.notice.uptodate"] = "最新バージョンです。";
            m["update.notice.downloading"] = "更新をダウンロードしています…";
            m["update.notice.cancelled"] = "ダウンロードをキャンセルしました。";
            m["update.notice.skipped"] = "v{0} をスキップしました。さらに新しいバージョンがあれば再度通知します。";
            m["src.summary"] = "ソース {0} 件 · 有効 {1} · 無効 {2} · 合計 {3} 枚";
            m["src.page.note"] = "複数フォルダの画像を 1 つのローテーションにまとめます。個別に有効 / 無効を切り替えられます。";
            m["src.list.title"] = "ソース一覧";
            m["src.empty"] = "壁紙ソースがまだありません。右上の「フォルダーを追加」から始めてください。";
            m["src.manage"] = "ソースを管理";
            m["src.manual"] = "壁紙を選択";
            m["src.manual.badge.on"] = "有効 · {0} 枚";
            m["src.manual.badge.off"] = "無効";
            m["rot.page.note"] = "壁紙の配置方法、切り替え頻度、選択順を決めます。";
            m["rot.keycap.capture"] = "組み合わせキーを押す…";
            m["ov.kbd.hint"] = "いつでも {0} で次の壁紙 · {1} で前の壁紙";
            m["gen.page.note"] = "起動時の動作、表示言語、外観。";

            m["src.subscribe"] = "壁紙ソースを購読";
            m["cloud.cache.title"] = "クラウド壁紙キャッシュ";
            m["cloud.cache.used"] = "使用量 {0} / {1}";
            m["cloud.cache.ready"] = "準備完了 {0} 枚";
            m["cloud.cache.clear"] = "キャッシュを整理";
            m["cloud.cache.confirm.title"] = "クラウド壁紙キャッシュを整理しますか？";
            m["cloud.cache.confirm.body"] = "ダウンロード済みのクラウド壁紙を約 {0} 削除します。購読は保持され、オンライン時に再ダウンロードされます。現在表示中の壁紙は消えません。";
            m["cloud.cache.cleared"] = "クラウド壁紙キャッシュを整理しました";
            m["cloud.status.paused"] = "一時停止";
            m["cloud.status.fetching"] = "クラウド壁紙を準備中";
            m["cloud.status.ready"] = "準備完了";
            m["cloud.status.offline.cached"] = "オフライン・キャッシュを使用";
            m["cloud.status.offline.empty"] = "ネットワークに接続できません。後ほど再試行します";
            m["cloud.status.rate.wallhaven"] = "Wallhaven のリクエスト制限中です。自動的に再試行します";
            m["cloud.status.rate.generic"] = "リクエストが多すぎます。自動的に再試行します";
            m["cloud.status.invalidkey"] = "API キーが無効です · クリックして編集";
            m["cloud.status.empty"] = "条件に合う画像が見つかりません · 編集";
            m["cloud.status.cachefull"] = "キャッシュがいっぱいです · キャッシュを整理";
            m["cloud.source.commons"] = "Wikimedia Commons";
            m["cloud.source.wallhaven"] = "Wallhaven";
            m["cloud.form.title"] = "壁紙ソースを購読";
            m["cloud.form.hint"] = "見たいタグと壁紙ソースを選んでください。保存すると自動でダウンロードし、ローテーションに使われます。";
            m["cloud.form.commons.desc"] = "自由ライセンスの写真とアート · 作者とライセンスを表示";
            m["cloud.form.wallhaven.desc"] = "高解像度壁紙コミュニティ · SFW 公開フィードのみ";
            m["cloud.form.cancel"] = "キャンセル";
            m["cloud.form.submit"] = "購読設定を保存";
            m["cloud.form.official"] = "公式サイト";
            m["cloud.form.tags"] = "有効なタグ";
            m["cloud.form.tags.note"] = "複数可、1 つ以上選んでください。選んだタグをまとめて提案します。";
            m["cloud.form.sources"] = "有効な壁紙ソース";
            m["cloud.form.sources.note"] = "チェックしたソースは一緒に更新・ローテーションされます。名前をクリックすると公式サイトを開きます。";
            m["cloud.form.tags.required"] = "タグを 1 つ以上選んでください";
            m["cloud.form.sources.required"] = "壁紙ソースを 1 つ以上選んでください";
            m["cloud.tag.popular"] = "人気";
            m["cloud.tag.nature"] = "自然風景";
            m["cloud.tag.animals"] = "動物";
            m["cloud.tag.astronomy"] = "天文学";
            m["cloud.tag.architecture"] = "建築";
            m["cloud.tag.city"] = "都市";
            m["cloud.tag.ocean"] = "海";
            m["cloud.tag.flowers"] = "花";

            m["gen.reset.title"] = "設定をリセット";
            m["gen.reset.note"] = "一般オプションを既定値に戻します。壁紙ソース、手動選択、クラウド購読、ホットキー、自動起動、ディスプレイの割り当ては保持されます。";
            m["gen.reset.diff"] = "{0} 件の設定が既定値と異なります";
            m["gen.reset.same"] = "すべての設定が既定値です";
            m["gen.reset.all"] = "すべて既定値に戻す";
            m["gen.reset.confirm.title"] = "{0} 件の設定をリセットしますか？";
            m["gen.reset.confirm.intro"] = "次の設定が既定値に戻ります：{0}";
            m["gen.reset.confirm.more"] = "ほか {0} 件";
            m["gen.reset.confirm.keep"] = "壁紙ソース、手動選択、クラウド購読、ホットキー、自動起動、ディスプレイの割り当ては保持されます。";
            m["gen.reset.confirm.backup"] = "先にバックアップを書き出す";
            m["gen.reset.confirm.ok"] = "リセット";
            m["gen.reset.confirm.cancel"] = "キャンセル";
            m["gen.reset.done"] = "{0} 件の設定をリセットしました";
            m["gen.reset.undo"] = "元に戻す";
            m["gen.reset.tip"] = "「{0}」を既定値に戻す";
            m["gen.reset.menu"] = "既定値に戻す：{0}";
            m["gen.reset.backup.done"] = "バックアップを書き出しました：{0}";
            m["gen.reset.backup.fail"] = "バックアップに失敗しました：{0}";
            m["gen.reset.words.on"] = "オン";
            m["gen.reset.words.off"] = "オフ";

            m["help.title"] = "ヘルプ";
            m["help.sub"] = "左で項目を選び、右で本文を読みます。設定後はステータスバーの「保存」を忘れずに。";
            m["help.toc"] = "項目";
            m["help.gotit"] = "閉じる";

            m["nav.scenes"] = "シーン";
            m["scene.page.note"] = "設定のスナップショットを保存し、トレイメニューまたは自動トリガーで切り替えます。";
            m["scene.new"] = "新しいシーン";
            m["scene.list.title"] = "シーン一覧";
            m["scene.list.note"] = "{0} 件のシーン · 現在：{1}";
            m["scene.default.name"] = "デフォルト";
            m["scene.day.mon"] = "月";
            m["scene.day.tue"] = "火";
            m["scene.day.wed"] = "水";
            m["scene.day.thu"] = "木";
            m["scene.day.fri"] = "金";
            m["scene.day.sat"] = "土";
            m["scene.day.sun"] = "日";
            m["scene.day.every"] = "毎日";
            m["scene.day.weekdays"] = "平日";
            m["scene.day.weekend"] = "週末";
            m["scene.desc.time"] = "{0} {1}–{2}";
            m["scene.desc.foreground"] = "前景アプリ {0}";
            m["scene.desc.power"] = "{0}";
            m["scene.power.ac"] = "電源に接続";
            m["scene.power.battery"] = "バッテリー駆動";
            m["scene.trigger.manual"] = "手動切替のみ";
            m["scene.trigger.auto1"] = "自動：{0}";
            m["scene.trigger.autoN"] = "自動：{0}";
            m["scene.combine.or.raw"] = " または ";
            m["scene.combine.and.raw"] = " かつ ";
            m["scene.time.range"] = "{0} {1}–{2}";
            m["scene.err.name.empty"] = "シーン名を入力してください";
            m["scene.err.name.long"] = "シーン名は {0} 文字以内にしてください";
            m["scene.err.name.chars"] = "シーン名に制御文字は使用できません";
            m["scene.err.name.reserved"] = "その名前はデフォルトシーンの予約名です";
            m["scene.err.name.dup"] = "同じ名前のシーン「{0}」が既にあります";
            m["scene.err.cond.invalid"] = "無効なトリガー条件です";
            m["scene.err.cond.time.days"] = "時間帯条件には曜日を 1 つ以上選んでください";
            m["scene.err.cond.time.format"] = "時刻は HH:mm 形式で指定してください";
            m["scene.err.cond.time.same"] = "開始と終了は同じにできません（終日なら 00:00–23:59、深夜跨ぎなら終了を開始より前に）";
            m["scene.err.cond.exe"] = "前景アプリは .exe で終わるファイル名にしてください";
            m["scene.err.cond.power"] = "電源状態は「電源に接続」か「バッテリー駆動」のみです";
            m["scene.err.cond.type"] = "不明なトリガー条件の種類です";
            m["scene.err.cond.combine"] = "条件の組み合わせ方が無効です";
            m["scene.err.cond.toomany"] = "トリガー条件は最大 {0} 件までです";
            m["scene.err.cond.self.exe"] = "条件が矛盾しています：前景アプリを {0} と {1} の両方にはできません";
            m["scene.err.cond.self.power"] = "条件が矛盾しています：「{0}」と「{1}」は同時に成立しません";
            m["scene.err.cond.self.time"] = "条件が矛盾しています：時間帯「{0}」と「{1}」は重なりません";
            m["scene.err.cond.quote"] = "条件「{0}」";
            m["scene.err.branch.quote"] = "「{0}」";
            m["scene.err.conflict.time"] = "シーン「{0}」と競合：時間帯「{1}」と「{2}」が {3} で重なります。";
            m["scene.err.conflict.exe"] = "シーン「{0}」と競合：{1} を前景で実行中に双方が発動する可能性があります。";
            m["scene.err.conflict.power"] = "シーン「{0}」と競合：「{1}」のときに双方が発動する可能性があります。";
            m["scene.err.conflict.any"] = "シーン「{0}」と競合：本シーンの「いずれかを満たす」の {1} と相手の {2} が同時に成立します。";
            m["scene.err.conflict.generic"] = "シーン「{0}」と競合：{1} と相手の {2} が同時に成立します。";
            m["scene.err.no.source"] = "壁紙ソースを 1 つ以上有効にしてください";
            m["scene.err.save"] = "シーンの保存に失敗しました：scenes.json に書き込めません";
            m["scene.badge.default"] = "デフォルト";
            m["scene.badge.current"] = "現在";
            m["scene.badge.drift"] = "このシーンの設定を適用後に他の設定も変更しました";
            m["scene.badge.warn"] = "注意";
            m["scene.row.menu"] = "シーンメニュー";
            m["scene.menu.activate"] = "このシーンを有効化";
            m["scene.menu.activate.currentHint"] = "このシーンの設定を再適用し、現在の変更を上書きします";
            m["scene.menu.duplicate"] = "複製";
            m["scene.menu.edit"] = "編集";
            m["scene.menu.delete"] = "削除";
            m["scene.duplicate.base"] = "新しいシーン";
            m["scene.duplicate.counter"] = "（{0}）";
            m["scene.status.duplicated"] = "「{0}」として複製しました";
            m["scene.menu.delete.defaultHint"] = "デフォルトシーンは削除できません";
            m["scene.actions"] = "その他の操作：{0}";
            m["scene.detail.sources"] = "壁紙ソース";
            m["scene.detail.style"] = "表示方法";
            m["scene.detail.interval"] = "切替間隔";
            m["scene.detail.order"] = "画像の順序";
            m["scene.detail.aspect"] = "画面の向きに合わせる";
            m["scene.detail.color"] = "カラーリズム";
            m["scene.detail.display"] = "ディスプレイ";
            m["scene.detail.triggers"] = "自動トリガー";
            m["scene.detail.noSources"] = "有効な壁紙ソースがありません";
            m["scene.detail.sources.count"] = "有効 {0} / 全 {1}";
            m["scene.detail.bind.count"] = "ディスプレイ {0} → {1} ソース";
            m["scene.detail.bind.follow"] = "ディスプレイ {0} → グローバル";
            m["scene.detail.bind.disconnected"] = "未接続のバインド {0} 件を保持";
            m["scene.detail.bind.fallback"] = "一部のバインド元が利用不可のためグローバルプールを使用";
            m["scene.warn.missingSources"] = "参照している壁紙ソース {0} 件が存在しません";
            m["scene.warn.noSource"] = "スナップショットに使用可能な壁紙ソースがありません";
            m["scene.form.new"] = "新しいシーン";
            m["scene.form.editTitle"] = "シーンを編集";
            m["scene.form.name"] = "名前";
            m["scene.form.name.placeholder"] = "例：深夜作業";
            m["scene.form.name.note"] = "必須、40 文字以内、既存シーンと重複不可";
            m["scene.form.name.count"] = "{0}/{1}";
            m["scene.form.triggers.note"] = "条件を満たすとこのシーンへ自動的に切り替わります。複数の条件は「かつ／または」で組み合わせられます。";
            m["scene.form.snapshot.note"] = "このシーンを適用したときの壁紙設定です。";
            m["scene.form.display.note"] = "このシーンを適用したときのマルチディスプレイ動作です。";
            m["scene.form.snapshot"] = "壁紙設定";
            m["scene.form.fillCurrent"] = "現在の設定で埋める";
            m["scene.form.sources"] = "有効な壁紙ソース";
            m["scene.form.noSources"] = "壁紙ソースがまだありません";
            m["scene.form.style"] = "表示方法";
            m["scene.form.interval"] = "切替間隔";
            m["scene.form.order"] = "画像の順序";
            m["scene.form.aspect"] = "画面の向きに合わせる";
            m["scene.form.color"] = "カラーリズム";
            m["scene.form.colorMode"] = "カラーリズムを有効にする";
            m["scene.form.colorSlide"] = "カラースライド";
            m["scene.form.colorRhythm"] = "昼夜リズム";
            m["scene.form.colorDim"] = "夜間の暗転";
            m["scene.form.display"] = "ディスプレイ設定";
            m["scene.form.display.bindAll"] = "壁紙ソース：すべて";
            m["scene.form.display.boundN"] = "壁紙ソース：{0} 件";
            m["scene.form.display.locked"] = "共有モードでは全画面が同じプールを使います";
            m["scene.form.display.single"] = "現在 1 台のみ：共有／同時動作として機能し、2 台目を接続すると復帰します";
            m["scene.form.display.span"] = "またぐ表示では共有・同時更新に固定されます";
            m["scene.form.display.disconnected"] = "未接続ディスプレイのバインド {0} 件をスナップショットに保持します";
            m["scene.form.display.bindDisabled"] = "バインド先の {0} 件が無効のため、グローバルプールにフォールバックします";
            m["scene.form.triggers"] = "自動トリガー条件";
            m["scene.form.defaultNoTriggers"] = "デフォルトシーンには自動トリガーがありません。自動シーンが一致しないときはここに戻ります";
            m["scene.form.triggers.empty"] = "自動トリガーが無い場合、トレイメニューからの手動切替のみになります。";
            m["scene.form.addCondition"] = "条件を追加";
            m["scene.form.cond.time"] = "時間帯";
            m["scene.form.cond.foreground"] = "前景アプリ";
            m["scene.form.cond.power"] = "電源状態";
            m["scene.form.cond.remove"] = "条件を削除";
            m["scene.form.cond.limit"] = "条件は最大 8 件";
            m["scene.form.cond.oneEach"] = "条件の種類ごとに 1 件まで追加できます";
            m["scene.form.cond.oneTime"] = "シーンに追加できる時間帯条件は 1 件までです";
            m["scene.form.time.start"] = "開始";
            m["scene.form.time.end"] = "終了";
            m["scene.form.time.nextDay"] = "翌日";
            m["scene.form.exe.refresh"] = "更新";
            m["scene.form.exe.hint"] = "前景ウィンドウで判定します。バックグラウンド実行は対象外。UWP アプリは ApplicationFrameHost.exe と表示されることがあります。";
            m["scene.form.exe.pick"] = "アプリを選択";
            m["scene.form.exe.empty"] = "選択できる前景アプリがありません";
            m["scene.form.combine.all"] = "すべて満たす（かつ）";
            m["scene.form.combine.any"] = "いずれかを満たす（または）";
            m["scene.form.combine.allHint"] = "すべての条件が同時に成立したときのみ発動";
            m["scene.form.combine.anyHint"] = "いずれか 1 つが成立したら発動";
            m["scene.form.combine.cap"] = "条件の組み合わせ";
            m["scene.form.cancel"] = "キャンセル";
            m["scene.form.save"] = "保存";
            m["scene.form.close"] = "閉じる";
            m["edit.undo"] = "元に戻す";
            m["edit.cut"] = "切り取り";
            m["edit.copy"] = "コピー";
            m["edit.paste"] = "貼り付け";
            m["edit.selectAll"] = "すべて選択";
            m["scene.form.errMore"] = "ほか {0} 件";
            m["scene.form.subtitle"] = "壁紙設定を保存し、手動または条件で自動切替します";
            m["scene.form.sources.count"] = "{0}/{1} 選択中";
            m["scene.form.display.mode"] = "表示モード";
            m["scene.form.display.update"] = "更新方式";
            m["scene.form.display.indepHint"] = "各ディスプレイは割り当てたソースを使用し、未割り当ては上記の有効なソースを使用します。";
            m["scene.form.time.hour"] = "時";
            m["scene.form.time.min"] = "分";
            m["scene.delete.title"] = "シーンを削除";
            m["scene.delete.body"] = "シーン「{0}」を削除しますか？元に戻せません。現在のシーンの場合はデフォルトシーンに切り替えてそのスナップショットを適用します。トリガー条件も一緒に削除されます。";
            m["scene.delete.confirm"] = "削除";
            m["scene.status.applied"] = "シーンを切り替えました：{0}";
            return m;
        }

        // ================= help content =================
        // Line kinds: 0 = body, 1 = section head, 2 = title.
        public struct HelpLine
        {
            public readonly int Kind;
            public readonly string Text;
            public HelpLine(int kind, string text) { Kind = kind; Text = text; }
        }

        public static HelpLine[] HelpContent()
        {
            if (Language == En) return BuildHelpEn();
            if (Language == Ja) return BuildHelpJa();
            return BuildHelpZh();
        }

        private static HelpLine[] BuildHelpZh()
        {
            return new HelpLine[]
            {
                new HelpLine(1, "界面一览"),
                new HelpLine(0, "  • 左侧导航共三页：概览 / 壁纸源 / 常规。"),
                new HelpLine(0, "  • 改完设置（壁纸源列表也一样）点一次底部状态栏右侧的「保存」才写盘；有未保存改动时状态栏会提示。"),
                new HelpLine(0, "  • 标题栏右侧依次是帮助、最小化 / 关闭；点关闭只是收进托盘。"),
                new HelpLine(0, ""),
                new HelpLine(1, "壁纸源"),
                new HelpLine(0, "  • 在「壁纸源」页直接管理：右上角「添加文件夹」新增一个源。"),
                new HelpLine(0, "  • 每行左边的开关＝启用 / 禁用该源，行尾的垃圾桶＝从列表里移除。"),
                new HelpLine(0, "  • 禁用只是暂时移出轮换，图片与已勾选的壁纸都保留，重新打开开关即恢复。"),
                new HelpLine(0, "  • 每行显示了该源的壁纸数量（递归统计子文件夹，只计支持的壁纸格式）；文件夹不存在会显示「不可用」。"),
                new HelpLine(0, "  • 「启用全部 / 禁用全部」批量切换，「重新统计」重新数一遍数量。"),
                new HelpLine(0, "  • 可以添加多个文件夹，只有启用的源会进入同一个轮换池。"),
                new HelpLine(0, ""),
                new HelpLine(1, "轮换与外观"),
                new HelpLine(0, "  • 「概览」页中间一行直接改三件事：壁纸怎么铺（填充 / 适应 / 拉伸 / 平铺 / 居中 / 跨屏）、多久换一次（1 分钟至 24 小时）、按随机顺序还是列表顺序挑。"),
                new HelpLine(0, "  • 「常规」页控制开机自动启动、浅色 / 深色主题、界面语言（中文 / English / 日本語）。"),
                new HelpLine(0, "  • 主题与语言点选即生效、立即写入配置；其余设置需要点「保存」。"),
                new HelpLine(0, ""),
                new HelpLine(1, "快捷键"),
                new HelpLine(0, "  • 默认：Ctrl+9 = 下一张，Ctrl+8 = 上一张（可在「常规」页重新绑定）。"),
                new HelpLine(0, "  • 主键盘与小键盘数字键都支持。"),
                new HelpLine(0, "  • 「上一张」可连续回退，最远回到本次启动时显示的那张壁纸。"),
                new HelpLine(0, ""),
                new HelpLine(1, "手动挑选壁纸"),
                new HelpLine(0, "  • 入口在「壁纸源」页的「手动挑选壁纸」；勾选至少一张就进入手动模式，全部取消勾选即退出。"),
                new HelpLine(0, "  • 定时轮换与「下一张」只从勾选的壁纸里挑，随机顺序开关照常生效。"),
                new HelpLine(0, "  • 顶部输入框按文件名筛选，「全选 / 全不选 / 反选」只作用于当前筛选出的图片。"),
                new HelpLine(0, "  • 有多个源时顶部还有源筛选器；再次打开时默认只显示上次勾选的壁纸。"),
                new HelpLine(0, "  • 勾选集合存在配置里，重启后保持；之后新增的图片默认未勾选。"),
                new HelpLine(0, "  • 「上一张」属于历史回退，不受勾选限制。"),
                new HelpLine(0, "  • 挑完点「保存并关闭」，一次性保存并退出；窗口若有未保存改动会先询问。"),
                new HelpLine(0, ""),
                new HelpLine(1, "支持的图片格式"),
                new HelpLine(0, "  • jpg / png / jfif / bmp / webp / gif / tiff。"),
                new HelpLine(0, "  • 自动跳过系统隐藏文件（如 Thumbs.db）与损坏的图片。"),
                new HelpLine(0, ""),
                new HelpLine(1, "新增壁纸何时生效"),
                new HelpLine(0, "  • 程序不实时监控文件夹；定时到点会重新扫描并挑一张新壁纸（手动「下一张」则先走历史）。"),
                new HelpLine(0, "  • 新增图片会自动纳入轮换；随机模式下会重新洗牌，之后很快就能轮到新图。"),
                new HelpLine(0, "  • 「上一张」与「下一张」在本次启动的历史里来回走：回退后按「下一张」会先恢复刚才回退掉的那张，历史走完才会重新扫描挑新图。"),
            };
        }

        private static HelpLine[] BuildHelpEn()
        {
            return new HelpLine[]
            {
                new HelpLine(1, "The window at a glance"),
                new HelpLine(0, "  • Three pages down the left: Overview / Sources / General."),
                new HelpLine(0, "  • After changing anything - the source list included - press Save on the right of the status bar. The bar warns while changes are unsaved."),
                new HelpLine(0, "  • The buttons at the right of the title bar are Help, then minimise / close. Closing only puts the window back in the tray."),
                new HelpLine(0, ""),
                new HelpLine(1, "Wallpaper sources"),
                new HelpLine(0, "  • Manage them right on the Sources page: Add folder in the top right starts a new source."),
                new HelpLine(0, "  • The switch at the left of a row enables or disables that source; the bin at the end of the row removes it."),
                new HelpLine(0, "  • Disabling only takes a source out of rotation: its files and its checked wallpapers are kept, and switching it back on restores everything."),
                new HelpLine(0, "  • Each row shows how many wallpapers the source holds (recursive, subfolders included, supported formats only). A missing folder is marked Unavailable."),
                new HelpLine(0, "  • Enable all / Disable all toggle every row at once; Recount re-reads the counts."),
                new HelpLine(0, "  • Several folders are fine, but only the enabled ones feed the one rotation pool."),
                new HelpLine(0, ""),
                new HelpLine(1, "Rotation and appearance"),
                new HelpLine(0, "  • The row in the middle of Overview changes the three things directly: how a wallpaper is laid out (fill / fit / stretch / tile / centre / span), how often it changes (1 minute to 24 hours), and whether the order is random or by list."),
                new HelpLine(0, "  • The General page holds Start with Windows, the light / dark theme and the interface language (中文 / English / 日本語)."),
                new HelpLine(0, "  • Theme and language apply and are written to the config the moment they are picked; everything else waits for Save."),
                new HelpLine(0, ""),
                new HelpLine(1, "Hotkeys"),
                new HelpLine(0, "  • Defaults: Ctrl+9 = next wallpaper, Ctrl+8 = previous. Both are rebindable on the General page."),
                new HelpLine(0, "  • Both the main-row and the numeric keypad digits work."),
                new HelpLine(0, "  • Previous steps back repeatedly, as far as the wallpaper shown when the program started."),
                new HelpLine(0, ""),
                new HelpLine(1, "Picking wallpapers by hand"),
                new HelpLine(0, "  • The entry point is Pick wallpapers on the Sources page. Checking at least one turns manual mode on; unchecking all of them turns it off."),
                new HelpLine(0, "  • While at least one is checked, timed rotation and Next draw only from the checked set; the random-order option keeps working."),
                new HelpLine(0, "  • The box at the top filters by file name. All / None / Invert affect only the images currently filtered in."),
                new HelpLine(0, "  • With several sources a source filter appears at the top, so you can pick per source; reopening the window shows the wallpapers checked last time."),
                new HelpLine(0, "  • The checked set lives in the config and survives a restart; images added later start unchecked."),
                new HelpLine(0, "  • Previous is a history walk and ignores the checked set."),
                new HelpLine(0, "  • Save and close stores the picks and leaves in one step; the window asks first if there is anything unsaved."),
                new HelpLine(0, ""),
                new HelpLine(1, "Supported image formats"),
                new HelpLine(0, "  • jpg / png / jfif / bmp / webp / gif / tiff."),
                new HelpLine(0, "  • Hidden system files (Thumbs.db and friends) and corrupted images are skipped automatically."),
                new HelpLine(0, ""),
                new HelpLine(1, "When new wallpapers take effect"),
                new HelpLine(0, "  • Folders are not watched in real time; every timer tick rescans and picks a fresh wallpaper (a manual Next walks the history first)."),
                new HelpLine(0, "  • Images added later join rotation automatically; in random mode the list is reshuffled, so new ones come up soon."),
                new HelpLine(0, "  • Previous and Next walk this session history: after stepping back, Next first restores the wallpaper you stepped away from, and only picks fresh images once the history runs out. Previous reaches back at most to the wallpaper shown at startup."),
            };
        }

        private static HelpLine[] BuildHelpJa()
        {
            return new HelpLine[]
            {
                new HelpLine(1, "画面の概要"),
                new HelpLine(0, "  • 左側のナビゲーションは三ページ：概要 / ソース / 一般。"),
                new HelpLine(0, "  • 設定（ソース一覧も同じ）を変えたら、ステータスバー右側の「保存」を一度押してください。未保存の変更があるとバーに表示されます。"),
                new HelpLine(0, "  • タイトルバー右側は、ヘルプ、最小化 / 閉じるの順です。閉じてもトレイに入るだけです。"),
                new HelpLine(0, ""),
                new HelpLine(1, "壁紙ソース"),
                new HelpLine(0, "  • 「ソース」ページで直接管理します。右上の「フォルダーを追加」で新規追加できます。"),
                new HelpLine(0, "  • 各行左のスイッチで有効 / 無効を切り替え、行末のゴミ箱で一覧から削除します。"),
                new HelpLine(0, "  • 無効にしてもローテーションから外れるだけで、画像とチェック済みの壁紙は保持されます。元に戻すのはスイッチを入れるだけです。"),
                new HelpLine(0, "  • 各行にそのソースの壁紙数が表示されます（サブフォルダーを含めて再帰集計、対応形式のみ）。フォルダーが無い場合は「利用不可」と表示されます。"),
                new HelpLine(0, "  • 「すべて有効 / すべて無効」で一括切り替え、「数を再計算」で数え直します。"),
                new HelpLine(0, "  • 複数フォルダーを追加できますが、有効なソースだけが一つのローテーションプールに入ります。"),
                new HelpLine(0, ""),
                new HelpLine(1, "ローテーションと外観"),
                new HelpLine(0, "  • 「概要」ページの中央の行で三つを直接変えられます：表示方法（全画面 / フィット / 伸縮 / タイル / 中央 / 複数画面）、切り替え間隔（1分〜24時間）、ランダム順かリスト順か。"),
                new HelpLine(0, "  • 「一般」ページには、Windows 起動時の自動開始、ライト / ダークテーマ、表示言語（中文 / English / 日本語）があります。"),
                new HelpLine(0, "  • テーマと言語は選んだ瞬間に反映され設定に書き込まれます。その他の設定は「保存」が必要です。"),
                new HelpLine(0, ""),
                new HelpLine(1, "ホットキー"),
                new HelpLine(0, "  • 既定：Ctrl+9 = 次の壁紙、Ctrl+8 = 前の壁紙（「一般」ページで変更可能）。"),
                new HelpLine(0, "  • メインキーボードとテンキーの数字の両方に対応しています。"),
                new HelpLine(0, "  • 「前の壁紙」は連続して戻れます。起動時に表示されていた壁紙まで戻れます。"),
                new HelpLine(0, ""),
                new HelpLine(1, "手動で壁紙を選ぶ"),
                new HelpLine(0, "  • 入口は「ソース」ページの「壁紙を手動で選ぶ」です。1 枚でもチェックすれば手動モードになり、すべて外すと解除されます。"),
                new HelpLine(0, "  • チェックした壁紙がある間は、定時ローテーションと「次の壁紙」はチェック済みのものからだけ選ばれます。ランダム順の設定はそのまま動作します。"),
                new HelpLine(0, "  • 上部の入力欄でファイル名を絞り込めます。「全選択 / 全解除 / 反転」は現在絞り込まれた画像にのみ作用します。"),
                new HelpLine(0, "  • ソースが複数ある場合は上部にソース絞り込みが出ます。次に開くと、前回チェックした壁紙だけが表示されます。"),
                new HelpLine(0, "  • チェック内容は設定に保存され、再起動後も保持されます。後から追加した画像は既定で未チェックです。"),
                new HelpLine(0, "  • 「前の壁紙」は履歴をたどるもので、チェックの対象外です。"),
                new HelpLine(0, "  • 「保存して閉じる」で保存と終了を一度に行います。未保存の変更がある場合は先に確認されます。"),
                new HelpLine(0, ""),
                new HelpLine(1, "対応画像形式"),
                new HelpLine(0, "  • jpg / png / jfif / bmp / webp / gif / tiff。"),
                new HelpLine(0, "  • 隠しシステムファイル（Thumbs.db など）と破損画像は自動的にスキップされます。"),
                new HelpLine(0, ""),
                new HelpLine(1, "新しい壁紙が反映されるタイミング"),
                new HelpLine(0, "  • フォルダーはリアルタイム監視されません。タイマーの時刻に再スキャンして新しい壁紙を選びます（手動の「次の壁紙」はまず履歴をたどります）。"),
                new HelpLine(0, "  • 追加した画像は自動的にローテーションに加わります。ランダムモードではシャッフルされ、まもなく新しい画像が登場します。"),
                new HelpLine(0, "  • 「前の壁紙」と「次の壁紙」は今回の起動中の履歴を行き来します。戻った後に「次の壁紙」を押すと、まず戻った直前の壁紙が復元され、履歴を使い切ってから新しい画像を選びます。"),
            };
        }
    }
}
