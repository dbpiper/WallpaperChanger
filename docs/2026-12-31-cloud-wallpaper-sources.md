# 其他壁纸软件的云端图库从哪来？——公共图库 API 与自营图库调研

> 调研与链接访问日期：**2026-12-31**（北京时间口径）。范围：Windows 桌面壁纸软件为主，补充 Android 与 UGC 市场；只做资料调研，未改产品代码。本文不是法律意见，涉及商用发行或正式接入前，应以对方最新条款和书面许可为准。
>
> 证据标记：**✅ 一手确认**＝官方文档、官方条款、官方商店/官网、开源仓库源码/README，或本次直接请求实测；**◐ 部分确认/有边界**＝官方材料只覆盖一部分，或实践与条款存在张力；**❓ 未确认**＝只有第三方说法或本次没能验证。每条关键结论后都给了出处。

## 一句话结论

**有代表性的壁纸软件，主流做法其实是“自营图库 / 社区投稿 / 创意工坊”，而不是直接接公共免费图片 API。** Wallpaper Engine 靠 Steam 创意工坊的创作者投稿；Lively 在自己的开源代码里接了自营 Gallery；Backiee、Zedge、元气桌面、飞火、360 壁纸是自建内容平台；微软 Bing 壁纸用自家的 Bing 首页图库。

公共图库 API 更多出现在个人项目、开源小工具和独立 Android 应用里。但它们现在并不是“拿来就能做壁纸软件”的免费原料：**Unsplash 和 Pexels 的 API 规则明确把第三方壁纸应用排除在外；Pixabay 限制独立再分发并禁止长期外链；Bing 没有正式开放“每日壁纸 API”，且图片默认只许个人非商用；Reddit 自 2026-10-31 起停止接受新的公共 API 申请；ArtStation 条款禁止抓取；Steam 创意工坊是带账号和版权同意的生态，不是通用图库。**（见下文逐项出处）

## 先分清两种模式

| 模式 | 图从哪来、谁存 | 软件方的负担 | 一手例子 |
|---|---|---|---|
| **A. 自营图库 / UGC 社区** | 自己采购、自制或策展图片，或让创作者上传；图片通常存在自家 CDN，软件只是自家图库的客户端 | 服务器/CDN、审核、版权投诉、创作者激励、隐私合规；换来内容控制权和广告/会员/付费空间 | [Wallpaper Engine](https://www.wallpaperengine.io/en)、[Backiee](https://backiee.com/faq)、[元气桌面](https://desk.cheetahfun.com/privacy/yuanqiwallpaper-privacy-cn.html)、[360 壁纸](https://bizhi.360.cn/) |
| **B. 接公共图库 / 公共数据源** | 图片由第三方平台托管；软件调 API、网站内部接口或解析网页 | 申请 key、遵守速率和缓存规则、显示署名、处理 NSFW、跟接口变更；通常还要面对商用/再分发限制 | [Wallhaven API](https://wallhaven.cc/help/api)、[NASA APOD](https://api.nasa.gov/assets/json/apis.json)、[Wikimedia Commons API](https://www.mediawiki.org/wiki/Wikimedia_APIs/Rate_limits)，以及开源 Android 应用 [Aura](https://github.com/SysAdminDoc/Aura/blob/main/README.md) |

还有两种常被混进来的东西：

- **单一官方栏目**：Bing 首页每日图、Windows Spotlight。它们由微软自营，只在自家应用里是“官方来源”；对外没有同样的开放承诺。
- **创作者市集**：Steam 创意工坊、Zedge、Backiee 的上传区。看起来像“图库”，本质是授权和分发协议不同，不能当作公共领域或素材站。

## 速查：每个来源能不能直接拿来做壁纸软件

| 来源 | 官方公开 API | key | 第三方壁纸软件直接拉取 | 一句话原因 |
|---|---|---|---|---|
| **Wallhaven** | ✅ 有官方 v1 REST API | 可选；仅 NSFW/账号功能必须 | ◐ 技术上可行，商业与版权需自行取得许可 | SFW 可无 key；45 次/分钟；禁止爬虫/批量下载；图不是 Wallhaven 的 |
| **Unsplash** | ✅ 有官方 API | 必须；生产额度要申请 | ❌ 规则明确不欢迎第三方壁纸应用 | 禁止复制核心体验（点名 wallpaper applications）；必须热链+署名+上报下载 |
| **Pexels** | ✅ 有官方 API | 必须；**官方 API 页称新 key 发放暂停** | ❌ 明确不支持 | API FAQ 把 wallpaper apps 列为不符合资格；许可还禁止再分发到壁纸平台 |
| **Pixabay** | ✅ 有官方 API | 必须 | ◐ 有 API，但产品限制多，壁纸场景处灰区 | 不得长期外链、要缓存 24h、禁止批量下载；许可禁止独立再分发（点名 wallpaper） |
| **Lorem Picsum** | ✅ 有非正式公开接口 | 不用 | ◐ 能取图，但定位是占位图 | 图多来自早年 Unsplash 的 CC0 时期；无搜索分类；不保证可用性 |
| **Bing 每日图** | ❌ 没有正式对外 API；`HPImageArchive` 是首页数据接口 | 不用 | ❌ 不建议；需微软/版权方授权 | 微软自家应用可用；MSA 把 Bing 素材限定为个人非商用；图片多为通讯社/图库版权 |
| **NASA APOD** | ✅ 有；2026 年已迁到新 WordPress 接口 | 新接口实测免 key；旧 key 体系已迁移 | ◐ 可以，但要做版权过滤 | 只适合个人非商用背景或 NASA 自有公版图；很多 APOD 图归摄影师/机构 |
| **NASA Image Library** | ✅ 有公开搜索 API | 实测免 key | ◐ 可以，但需逐条核对权利 | NASA 内容一般不受美国版权保护，但图库混有第三方受版权内容 |
| **Wikimedia Commons** | ✅ MediaWiki API | 读不用 key；要合规 UA | ✅ 最接近可合法接入，但要做署名/许可 | 只收自由许可/公版；各图许可不同，需署名、部分 ShareAlike；2026 新速率限制 |
| **Reddit** | ◐ 有 Data API，但新接入基本关闭 | OAuth；审批 | ❌ 新项目不可行 | 2026-10-31 停收新申请；2027-03 剩余公共 API 结束；内容归用户，须响应删除 |
| **DeviantArt** | ✅ 有 OAuth 2.0 API | 要注册应用 | ❌ 不适合做通用壁纸源 | 仅“允许下载时”才能取原图；作品版权归作者；自适应限流；部分 browse 接口已删 |
| **ArtStation** | ❌ 未找到官方公开 API | — | ❌ 条款禁止 | 禁止抓取、聚合、让第三方下载/复制作品；2026 还加强了反自动抓取 |
| **Steam 创意工坊** | ✅ 有 Steam Web API，但不是图片 API | 要 Steamworks key | ❌ 不是通用素材源 | 需 Steam 账号/订阅与客户端生态；key 不得放客户端；创作者有版权与同意权 |

> 表中“❌”是产品/条款风险判断，不是法律裁决；“◐”表示存在技术上可做的路径，但不等于已获授权。

---

## 一、主流云端图库逐个核实

### 1. Wallhaven：有正式 API，最好接的“壁纸站”但图不是它的 ✅

- **是什么**：壁纸分享站，图片由用户上传，有 SFW / Sketchy / NSFW 三级内容分级。官方 FAQ 说**没有官方 App**，API key 足够访问账号设置。[官方 FAQ](https://wallhaven.cc/faq)
- **接入方式**：官方 v1 API 是 GET REST；搜索地址 `https://wallhaven.cc/api/v1/search`。不需要 key 也能搜公开 SFW 图；带 `apikey` 才按该账号设置/过滤器搜索，NSFW 必须用有效 key，否则访客看不到 NSFW，无效 key 也会 401。key 可放 `?apikey=` 或 `X-API-Key` 请求头。[官方 API 文档](https://wallhaven.cc/help/api)
- **下载限制**：官方文档写明 API 目前 **45 次/分钟**，超了返回 `429`；本次实测 SFW 搜索返回 `200`，响应头 `X-RateLimit-Limit: 45`、`X-RateLimit-Remaining: 44`。文档没有写“每天最多下载几张原图”的固定配额，但 FAQ 明确请求**不要运行抓取器或批量下载脚本**，原因是站点没有广告、买不起大带宽。[API 文档](https://wallhaven.cc/help/api)、[FAQ](https://wallhaven.cc/faq)、[本次实测请求](https://wallhaven.cc/api/v1/search?purity=100&categories=111&sorting=date_added&ratios=16x9&atleast=1920x1080&page=1)
- **版权/商用**：服务条款说用户保留自己内容权利，只授权 Wallhaven 在服务中展示分发；API 文档末尾写明 **“All images remain property of their original owners”**，API 免费、按现状提供、可能不提前通知就调整。它没有给第三方一个“可以拿去商用/再分发”的图片许可。因此“API 免费”只等于接口能用，不等于图能商用；要内置进对外发行的壁纸产品，应先拿 Wallhaven 或版权方的书面许可。[服务条款](https://wallhaven.cc/terms)、[API 文档](https://wallhaven.cc/help/api)
- **对 WallpaperChanger**：最贴合“高分壁纸、按分辨率筛”的来源，技术上适合做**用户可选、自备 key、默认只 SFW（如 `purity=100`）、限速、用在本地轮换**的来源；不要后台批量爬、不要绕过 NSFW 限制、不要在没弄清商业授权前默认内置。论坛里有人拿 John's Background Switcher 举例，但那只是用户发帖，不是 Wallhaven 的官方许可说明。[论坛讨论（非官方答复）](https://wallhaven.cc/forums/thread/4892)

### 2. Unsplash：官方 API 有，但规则明确挡住第三方壁纸应用 ✅

- **接入额度**：注册开发者账号并创建应用拿 Access Key；Demo 模式 **50 次/小时**，要公开给用户使用需申请 Production，通过后通常 **1,000 次/小时**。JSON API 请求计数，图片 CDN 请求不计数。[官方 API 文档](https://unsplash.com/documentation)、[何时申请更高额度](https://help.unsplash.com/en/articles/3887917-when-should-i-apply-for-a-higher-rate-limit)
- **硬性技术规则**：必须直接嵌入 API 返回的 `photo.urls` 图片地址（hotlink，不能先下到自己 CDN 再分发）；用户“设为壁纸”这类下载行为必须请求 `photo.links.download_location` / `/photos/:id/download`；必须署名摄影师和 Unsplash，并带回其主页的 UTM 链接；Access Key 和 Secret 要保密。[API 指南（官方 Help Center，更新于 2026-07-27）](https://help.unsplash.com/en/articles/2511245-unsplash-api-guidelines)、[热链规则](https://help.unsplash.com/en/articles/2511271-guideline-hotlinking-images)、[触发下载](https://help.unsplash.com/en/articles/2511258-guideline-triggering-a-download)、[署名格式](https://help.unsplash.com/en/articles/2511315-guideline-attribution)
- **最关键的排除**：官方 API 指南的 Usage Guidelines 第 3 条写明，**不得复制 Unsplash 的核心用户体验（非官方客户端、壁纸应用等）**；第 4 条还要求 API 用于“非自动化、高质量、真实体验”，不得滥用请求。也就是说，“壁纸软件自动轮换搜来的 Unsplash 图”正好撞在限制上，不只是额度问题。[API 指南](https://help.unsplash.com/en/articles/2511245-unsplash-api-guidelines)
- **普通 Unsplash License 与 API 不同**：普通网站下载的照片可免费用于商业/非商业、不强制署名（但不得汇编照片复制一个类似/竞争服务，也不得直接卖未修改的照片）。API 则额外强制署名和热链。**官方自己出壁纸应用可以；第三方通过 API 做壁纸软件不在欢迎范围。** [Unsplash License 官方 FAQ](https://help.unsplash.com/en/articles/2612315-can-i-use-unsplash-images-for-personal-or-commercial-projects)、[不能汇编竞争服务](https://help.unsplash.com/en/articles/2612331-why-can-t-i-compile-photos-from-unsplash-to-replicate-a-similar-or-competing-service)
- **旁证**：老教程常用的 `https://source.unsplash.com/random/1920x1080` 本次实测返回 **HTTP 503**；开源 Android 客户端 Resplash 虽然还能在商店查到，但现行官方规则已经不接纳这类壁纸应用（详见 Android 一节）。

### 3. Pexels：API 存在，但对壁纸应用是明确“不接受” ✅

- **接入额度**：Pexels 账号可申请 key，放在 `Authorization` 请求头。默认每 key **200 次/小时、20,000 次/月**；官方 Help Center 2026-12-23 的文章说额度提升申请目前暂停。[API 文档](https://www.pexels.com/api/documentation/)、[如何获得无限请求（更新于 2026-12-23）](https://help.pexels.com/hc/en-us/articles/900005852323-How-do-I-get-unlimited-requests)
- **关键变化**：截至 2026-12-31，Pexels 官方 API 首页写着 **“New API key issuance is currently paused and cannot be requested.”**（新 API key 发放暂停，无法申请）。[Pexels API 首页](https://www.pexels.com/api/)
- **对壁纸软件的明文限制**：API 文档的 Guidelines 直接写 **“You may not copy or replicate core functionality of Pexels (including making Pexels content available as a wallpaper app).”** API 首页 FAQ 也写“壁纸应用不符合我们的资格要求”；额度提升文章再次把 Wallpaper apps 列为不符合资格的情况。[API 文档](https://www.pexels.com/api/documentation/)、[API 首页 FAQ](https://www.pexels.com/api/)、[额度文章](https://help.pexels.com/hc/en-us/articles/900005852323-How-do-I-get-unlimited-requests)
- **署名/许可**：API 使用要求显著链接到 Pexels（如 “Photos provided by Pexels”），并尽可能署名摄影师和链接作品页。普通 Pexels License 允许免费商用、不强制署名，但禁止卖未修改副本、禁止暗示代言、禁止再分发到其他图库/壁纸平台。[API 文档](https://www.pexels.com/api/documentation/)、[Pexels License](https://www.pexels.com/license/)
- **结论**：对新的第三方壁纸软件，Pexels 应当直接划掉；即使过去拿到 key，把它用于壁纸 App 也与现行 API 规则冲突。

### 4. Pixabay：API 免费且额度高，但“壁纸产品”限制要仔细看 ◐

- **接入/额度**：需要登录后在文档里取 key；默认 **每 60 秒 100 次请求**（按 key 计，不按 IP），超限 429。官方要求结果缓存 **24 小时**、API 面向真人请求，**不得系统化批量下载**；每次搜索最多返回 500 条。[Pixabay API 文档](https://pixabay.com/api/docs/)
- **下载/外链限制**：返回的图片 URL 只能用于**临时显示搜索结果**，永久热链（在 App 里长期直接用 Pixabay 的图片地址）不允许；如果要用图，官方要求先下载到自己的服务器。全尺寸的 `fullHDURL` / `imageURL` 只对获批完整 API 权限的账号开放，普通返回多为预览/中等尺寸及最大 1280px 的 `largeImageURL`。[Pixabay API 文档](https://pixabay.com/api/docs/)
- **内容许可**：Pixabay Content License 允许免费商用、修改、免署名（但 API 要求显示结果时标明来源）；禁止把内容**独立再分发**，条款明确把 wallpaper 列在“未加创作努力、保持原样”的禁止例子中；某些商标、人物、建筑等还可能有额外权利。[许可摘要](https://pixabay.com/service/license-summary/)、[服务条款（更新于 2026-10-20）](https://pixabay.com/service/terms/)
- **判断**：Pixabay 是三家里唯一没有在 API 文档里直接写“禁止壁纸 App”的；但它仍是**有条件的源**，不是即插即用：要做服务端缓存、不能长期热链、不能批量下载、默认未必拿到全尺寸；而“把图做成壁纸分发”是否落入 standalone 禁令，需要 Pixabay 书面确认。对纯个人、少量、自己用 API 的本地轮换，风险与合规义务都显著低于对外发行的壁纸应用，但仍应遵守 key、缓存和限速规则。[API 文档](https://pixabay.com/api/docs/)、[服务条款](https://pixabay.com/service/terms/)

### 5. Lorem Picsum：免费占位图，不是壁纸图库 ✅

- **是什么**：`picsum.photos` 自称 “The Lorem Ipsum for photos”，给原型/设计提供随机占位照片；支持按尺寸、固定 seed、指定 id、灰度、模糊，`/v2/list` 每次默认 30 条。[官方网站](https://picsum.photos/)
- **接入**：实测 `/v2/list?page=1&limit=1` 返回 `200`，有 `author`、`width`、`height`、Unsplash 原图页 `url`、`download_url` 等字段；图片 URL 302 跳转到 CDN。不用 key；没有搜图/分类/纯壁纸筛选。[本次实测列表](https://picsum.photos/v2/list?page=1&limit=1)
- **许可要分清代码和图**：项目代码是 MIT；但图片内容不是 MIT。作者 David Marby 在 Hacker News 的说明是：图“大多来自几年前 Unsplash 的精选合集”，并明确说那时 Unsplash 还在用 CC0；因此这批老图是 CC0 时代素材，不是今天的 Unsplash License 图。[作者原帖说明](https://news.ycombinator.com/item?id=19774019)、[作者博客](https://dmarby.se/blog/lorem-picsum)、[GitHub 仓库](https://github.com/DMarby/picsum-photos)
- **稳定性**：作者博客说从未要求注册/key，也没主动限速，但曾因生产站点滥用而封禁过源；本质是小成本公益服务。数据也把图片指回 Unsplash，年代久、分辨率/内容参差，不适合作为“云端壁纸库”，最多做占位/网络测试或随机图片来源。[作者博客](https://dmarby.se/blog/lorem-picsum)
- **别混淆**：本文指原项目 `picsum.photos`；另有 `picsum.org` 自称是受开源项目启发的独立服务、与前者无关联，不应把两者许可说明混用。[picsum.org 的 About](https://picsum.org/about)

### 6. Bing 每日壁纸：微软官方 App 可以，第三方“免费 Bing API”不要当成正式授权 ✅ + ❓

- **谁在用，官方到底怎么做**：
  - Windows **Microsoft Bing Wallpaper** 是微软官方应用，微软下载中心页面显示版本 **1.1.471.0**、发布日期 **2026-11-04**，卖点是来自 Bing 首页的每日全球图片。[Microsoft Download Center](https://www.microsoft.com/en-us/download/details.aspx?id=101202)、[官方产品页](https://bingapps.microsoft.com/apps/wallpaper)
  - Android **Bing Wallpapers** 的 Google Play 列表开发者为 Microsoft Corporation；介绍写明收录 Bing 首页近 10 年图片、每天更新、可自动更换壁纸，并在 App 内有 Bing 图片搜索；页面显示 1000 万+ 下载。[Google Play − Bing Wallpapers](https://play.google.com/store/apps/details?id=com.microsoft.bing.wallpapers&hl=en)
- **正式 API 的现状**：微软的 **Bing Search APIs（含 Image Search）已于 2025-08-11 完全退役**，现有实例全部下线、不再接受新客户；官方给出的替代是给 Azure AI Agents 用的 Grounding with Bing Search，和壁纸图库不是一回事。[Microsoft Lifecycle 公告（2025-05-16）](https://learn.microsoft.com/en-us/lifecycle/announcements/bing-search-api-retirement)
- **`HPImageArchive.aspx` 的真实地位**：这是 Bing 首页自己取每日图的内部数据接口，不是微软以正式 API 产品发布的接口。本次实测 `GET https://www.bing.com/HPImageArchive.aspx?format=js&idx=0&n=1&mkt=en-US` 返回 `200`，含 `startdate`、`enddate`、`url`、`urlbase`、`title`、`copyright` 等；当天版权字段是 **“© Robert Harding/Adobe Stock”**，可见是通讯社/图库图库素材，不是微软自有图。[本次实测](https://www.bing.com/HPImageArchive.aspx?format=js&idx=0&n=1&mkt=en-US)
- **微软自己对它的态度**：Microsoft 的 `Windows-task-snippets` 仓库曾收录一个取 Bing 每日图 URI 的旧 UWP 示例，说明这条接口并非神秘逆向；但微软 Q&A 的 Microsoft External Staff 回复明确说，没有受支持的方法把所有历史 Bing 首页图都下载下来，公开接口 `n` 只支持 1–8；第三方也长期警告接口无文档、无 SLA、可能变更。[微软 GitHub 旧示例](https://github.com/microsoft/Windows-task-snippets/blob/master/tasks/Bing-image-of-the-day-URI.md)、[Microsoft Q&A 回复（2024-01）](https://learn.microsoft.com/en-us/answers/questions/1473961/bing-hpimagearchive-aspx-question)、[第三方接口说明（非微软）](https://cors.dev/guides/bing-image-of-the-day-api)
- **版权/授权红线**：Microsoft Services Agreement 的 “Bing and MSN” 条款写明 Bing / Microsoft Start 上的照片等素材仅供个人、非商业用途；下载、复制、再分发或用来做自己的产品，须经微软或权利方明确授权或法律允许。[Microsoft Services Agreement（Bing and MSN 条款）](https://www.microsoft.com/content/dam/microsoft/mlsd/documents/servicesagreement/MSA_2024_en-us.pdf)
- **官方也承认不是每张都能下**：Bing 支持页面说，大多数每日图可在首页“下载今日图片”作壁纸；**若某张图的许可限制不允许下载，就只给下载 Bing Wallpaper App 的链接**。所以“官方 App 里能看”不等于“能抓下来再分发”。[Microsoft Support − Explore the Bing homepage](https://support.microsoft.com/en-us/bing/explore-the-homepage)
- **第三方 Bing API 的现状**：现在仍有第三方封装/中转，例如 [BingWalls 开发者页](https://bingwalls.com/developers)（自述 JSON/MCP、免 key、15 个地区）和 GitHub 开源项目 [flow2000/bing-wallpaper-api](https://github.com/flow2000/bing-wallpaper-api)（自述 bing-wallpaper-api，抓取/归档后提供接口）。它们是第三方自己的服务，不是微软官方 API，也不继承任何图片授权；条款、稳定性、隐私与缓存策略要各自评估。产品里接它们只是把风险转给中间商，不会让图片自动变成可商用。❓ 本次未逐个审计这些服务的长期可用性和合法性。
- **对 WallpaperChanger**：如果只是满足个人换 Bing 日更，最干净的是让用户用微软官方 Bing Wallpaper；WallpaperChanger 自身不要把 `HPImageArchive` 或第三方 Bing API 包装成“免费可商用图源”。若将来要正式支持 Bing 风格日更，先联系微软/版权方取得允许的接入方式。

### 7. NASA：APOD 与图片库有公开接口，但“NASA 官网上的图”不全是公版 ✅

- **APOD 接口在 2026 年刚迁移**：NASA Open APIs 的官方 `apis.json` 写明，自 **2026-09-10** 起 APOD 已迁移到新的 WordPress API：`GET https://science.nasa.gov/wp-json/wp/v2/apod-basic`；**旧版 APOD API 于 2026-12-01 下线**；`concept_tags`、`hd`、`thumbs` 已停用；新文档是 APOD WordPress。（✅一手确认）[NASA Open APIs 数据源](https://api.nasa.gov/assets/json/apis.json)、[APOD 文档 PDF](https://api.nasa.gov/assets/files/apod/APOD-APIs-and-RSS-info.pdf)
- **本次实测**：新接口不带 key 返回 `200`，得到 2026-12-30 的记录，字段含 `date/title/permalink/media_type/explanation/credit/copyright/url/hdurl` 等；旧 `https://api.nasa.gov/planetary/apod?api_key=DEMO_KEY` 本次两次请求超时（与官方“已下线”一致，但超时本身不等于已核实全部地区都关闭）。旧门户的 DEMO_KEY 限速 30 次/IP/小时、50 次/IP/天，注册 key 默认 1,000 次/小时；这是 `api.nasa.gov` 旧体系规则，**不要直接假定它们就是新 WordPress 接口的限额**。新接口的独立限额本次未查到明确说明。[新 APOD 实测](https://science.nasa.gov/wp-json/wp/v2/apod-basic)、[NASA API 认证/旧限速](https://api.nasa.gov/assets/html/authentication.html)
- **不是每张都可随便用**：APOD 官方 About 写明，每张图会标注所有者/机构；**不少图有版权**，公开或商业使用必须向版权方取得许可，NASA/APOD 无权代授权。FAQ 明确回答：个人、非商业、非公开的屏幕背景属于 fair use 可以用；课堂非商业也可；商业用途需版权方许可。API 返回的 `copyright` 字段就是用来筛选/署名的，另要注意 `media_type` 可能是视频而非图片。[APOD About](https://science.nasa.gov/apod/apod-about/)、[APOD FAQ](https://science.nasa.gov/apod/apod-faq/)
- **NASA Image and Video Library**：官方 API 根 `https://images-api.nasa.gov`，端点 `/search`、`/asset/{nasa_id}`、`/metadata/{nasa_id}`、`/captions/{nasa_id}`；本次实测 `/search?q=andromeda&media_type=image&page_size=1` 返回 `200`，**不带 key**，响应也没有限流额度头。官方 Open APIs 列表也把它列为 NASA 图片/视频库接口。[NASA Open APIs 中 Images API 说明](https://api.nasa.gov/assets/json/apis.json)、[官方接口文档 PDF](https://images.nasa.gov/docs/images.nasa.gov_api_docs.pdf)、[本次实测](https://images-api.nasa.gov/search?q=andromeda&media_type=image&page_size=1)
- **NASA 素材使用规则**：NASA 图片/媒体一般不受美国版权保护，可用于教育、信息、事实性内容，NASA 应被署名为来源；但 NASA 标识/徽章受保护，不得暗示 NASA 为产品背书；网站偶有经许可使用的第三方版权素材，会标明版权方，NASA 的使用不传递权利给他人；商业宣传不得暗示 NASA 认可；含可识别人物还可能有肖像/公开权问题。[NASA Images and Media Usage Guidelines（2026 页）](https://www.nasa.gov/nasa-brand-center/images-and-media/)
- **结论**：APOD 适合“每天一张”的天文主题，接入简单；做产品时应优先要 `copyright` 为空/明确 NASA 公版的条目，或在 UI 保留来源/版权及跳转。NASA 图片库适合做太空/地球/航天主题搜索，不可把“来源 NASA”当作每张图都公版的充分条件。

### 8. Wikimedia Commons：可编程性最好、许可最透明的公共知识库 ✅

- **是什么/接口**：Wikimedia Commons 是维基媒体项目的自由媒体仓库，不是图库创业公司。通过 MediaWiki Action API 的 `action=query`（如 generator=search / prop=imageinfo）可取文件、缩略图和许可元数据；读操作无需 API key，写操作才需账号/OAuth。[Commons:API](https://commons.wikimedia.org/wiki/Commons:API)、[Wikimedia APIs 文档入口](https://www.mediawiki.org/wiki/Wikimedia_APIs)
- **2026 新限速**：官方文档说明 2026 年起对 Action API 等统一按身份限流，且规则仍在试验调整：没有任何识别特征的 IP 请求 **10 次/分钟**；带合规 `User-Agent` 的匿名机器人或浏览器未登录用户约 **200 次/分钟**；超限返回 429。要求 UA 带客户端名、联系邮箱或 URL；还建议按需缓存、不要高频轮询。[Wikimedia APIs/Rate limits（官方）](https://www.mediawiki.org/wiki/Wikimedia_APIs/Rate_limits)、[User-Agent policy](https://foundation.wikimedia.org/wiki/Policy:Wikimedia_Foundation_User-Agent_Policy)
- **内容许可**：Commons 只接受明确自由许可或在美国属公有领域的文件，不接受仅限非商业（CC BY-NC）的图片；常见是 CC0、公有领域、CC BY、CC BY-SA 等。许可义务因文件而异：至少署名/标明许可，BY-SA 等对改编有相同方式共享要求；带商标、人物肖像、建筑等还有非版权限制。必须逐文件读取许可元数据，不能给整个库贴一个“随便用”。[Commons:Licensing](https://commons.wikimedia.org/wiki/Commons:Licensing)、[Commons:Reusing content outside Wikimedia](https://commons.wikimedia.org/wiki/Commons:Reusing_content_outside_Wikimedia)
- **限制**：偏向百科全书/摄影/历史/艺术作品，不是按照壁纸审美和分辨率运营；质量差异大，需要自己筛“至少某分辨率、横图、文件许可允许商用、需要署名的元数据齐全”。但本次查到的 Wikimedia API/许可材料里没有专门排除壁纸应用的条款，是真正可编程的合法自由文化来源（仍须满足每张图许可）。

### 9. Reddit 壁纸板块：过去很流行，现在是死路 ❌/⏰ ✅

- **过去怎么做**：第三方客户端/插件读 `r/wallpapers` 等板块的帖子图，早期用公开 JSON 或 OAuth API；开源 Muzei 的 Reddit 插件 LiveWallpaperIt 就是例子。但 Reddit 现在明确要求审批、OAuth 和删除义务，旧的“无 key 读 JSON”不是合规捷径。
- **官方时间表（2026 新变化）**：Reddit 2026-10-08 Changelog（页面更新至 2026-12-26）明确：**2026-10-31 起不再接受新的公共 API 访问请求；2027-01-12 起开始回收未注册/未回应 Reddit 的 App 与用户 API 权限；2027-03 剩余公共 API 访问结束**，要把公共 Data API App/bot 迁去 Developer Platform（Devvit）。[Reddit Changelog − October 8, 2026](https://support.reddithelp.com/hc/en-us/articles/54353370049684-Changelog-October-8-2026)
- **Responsible Builder Policy（官方页面更新至 2026-12-29）**：任何通过 Reddit 服务访问 Reddit 数据都要事先申请并获明确批准；商业用途还要 Reddit 事先书面批准；所有开发者应使用 Developer Platform（Devvit），不支持的用例要联系 Reddit 讨论。[Responsible Builder Policy](https://support.reddithelp.com/hc/en-us/articles/42728983564564-Responsible-Builder-Policy)、[Developer Platform & Accessing Reddit Data](https://support.reddithelp.com/hc/en-us/articles/14945211791892-Developer-Platform-Accessing-Reddit-Data)
- **技术与内容规则**：Reddit Data API Wiki（更新至 2026-12-19）说必须用注册 OAuth token；对仍符合免费访问条件的，每 OAuth client 平均 **100 查询/分钟**（10 分钟窗口）；必须用唯一可识别的 User-Agent；用户删帖/删号要删除相关内容，建议任何用户内容最多存 48 小时。[Reddit Data API Wiki](https://support.reddithelp.com/hc/en-us/articles/16160319875092-Reddit-Data-API-Wiki)
- **内容版权**：Reddit Data API Terms 第 2.4 条写 User Content 属于用户而非 Reddit；给开发者的只是为运行 App 展示所必需的有限、可撤销许可，不得改内容（排版除外），须遵守作者另外的版权限制（如 all rights reserved、CC 许可）；第 3 条要求商业用途另签协议。[Reddit Data API Terms](https://redditinc.com/policies/data-api-terms)
- **实际案例**：开源 Android 应用 Aura 的 README 现在把 Reddit 改为 **“Legacy attribution only… Aura stopped reading Reddit”**，只对旧收藏保留署名并能打开/应用；同时 Picsum 也列成 legacy only。这比任何二手评论都更能说明靠 Reddit 做图源已经不可持续。[Aura README（当前 main）](https://github.com/SysAdminDoc/Aura/blob/main/README.md)
- **结论**：WallpaperChanger 不应为新的云图源接入 Reddit。即便只给个人用，Reddit 的政策也禁止未获批自动访问；从旧客户端抄代码会立刻过期。

### 10. DeviantArt：有正式 OAuth API，但作品不是公共图库 ✅

- **接入**：官方 OAuth 2.0 API，需 DeviantArt 账号并注册开发者应用拿 `client_id` / `client_secret`；支持授权码和 Client Credentials 等流程。所有请求要带 User-Agent 并使用 HTTP 压缩，否则会被拒绝；限流是**自适应**的，没有固定公开数值，超限 429，建议指数退避。[官方 API 文档 Getting Started](https://deviantart.readme.io/docs/getting-started)、[Errors / Rate Limits](https://deviantart.readme.io/docs/errors)
- **下载不是想下就下**：`GET /deviation/download/{deviationid}` 的说明是 “Get the original file download **(if allowed)**”，错误码有 “Deviation not downloadable”；单图详情里有 `is_downloadable` 字段。很多作品只是展示/付费/禁止下载，不是壁纸素材。[Deviation Download 文档](https://deviantart.readme.io/reference/deviation_download)、[Deviation 文档](https://deviantart.readme.io/reference/deviation_single)
- **API 自身在缩口**：官方 changelog 记录 **2024-07-01 移除了已废弃的 Browse 系列接口**，部分旧教程里的 `/browse/popular`、`/browse/newest` 等会失效；具体可用端点以最新文档为准。[DeviantArt API Changelog](https://deviantart.readme.io/docs/changelog)
- **版权**：API License Agreement 要求显示 DeviantArt 内容时按约定署名；DeviantArt 服务条款第 4 条写作品由创作者版权所有，未经 DeviantArt 或版权人明确书面同意，不得复制、分发、公开展示、表演或制作衍生作品。API 接入许可不等于每幅作品的再分发许可。[API License Agreement](https://www.deviantart.com/about/policy/api)、[DeviantArt Terms of Service](https://www.deviantart.com/about/policy/service)
- **结论**：适合做“查看我关注/收藏的艺术家作品”或链接回原站，不适合未授权抓热门图做随机壁纸库。

### 11. ArtStation：没有找到可用的官方公开图库 API，而且条款禁止抓取 ✅（条款）/❓（是否存在未公开合作）

- **现状**：本次检索未找到 ArtStation 面向第三方壁纸应用的官方公开 API 文档；网上所谓 ArtStation API 多为第三方非官方封装/抓取服务，不可当作授权。
- **条款**：ArtStation Terms of Service 第 5 条：只能通过站点提供的界面访问服务，只能用于自己的目的，不得向第三方转售/转移/提供；第 24(d)(9) 禁止未经书面许可收集、聚合、挖掘、抓取或使用上传内容来发布、出售、分发或让其他人使用/下载/复制；第 24(n) 还禁止除非明确允许外抓取/利用内容。2026 官方帮助还说与任何公司都没有允许抓取 ArtStation 内容的协议。[ArtStation Terms of Service](https://www.artstation.com/tos)、[ArtStation Help − Use of AI Software on ArtStation](https://help.artstation.com/en/articles/16155157-use-of-ai-software-on-artstation)
- **结论**：不管图像用于训练 AI 还是做壁纸，抓站都不在允许范围。只能通过官方合作/购买授权，或让用户仅保存自己有权的作品。

### 12. Steam 创意工坊 / Wallpaper Engine：UGC 生态的样板，不是开放图库 ✅

- **Wallpaper Engine 实际吃什么**：官方产品页说可以导入图片/视频/网页做壁纸，也可以免费使用 Steam 创意工坊里数十万至上百万张社区壁纸；这属于**付费软件 + 免费 UGC 订阅**，不是调用 Unsplash 等公共 API。官方 FAQ 说 Steam 只在下载/上传壁纸、安装更新时才需要，核心功能不依赖 Steam 常驻。[Wallpaper Engine 官网](https://www.wallpaperengine.io/en)、[Steam 商店页](https://store.steampowered.com/app/431960/Wallpaper_Engine/)
- **下载机制**：Steam 创意工坊页面写得很直白：用户点 “Subscribe”，Steam 记住订阅并在重装后自动再下载，Wallpaper Engine 启动后使用。内容有审核、版本、地区/年龄标记等平台机制。[Wallpaper Engine 创意工坊](https://steamcommunity.com/app/431960/workshop/)、[Steam 创意工坊说明](https://steamcommunity.com/workshop/about/?appid=431960)
- **版权与同意**：官方帮助说明移动端不能直接访问工坊，必须从 Windows 版传；要把工坊壁纸传到 Android，需要创作者接受专门的 Workshop Addendum，因为原 Steam Workshop Agreement 没覆盖这种跨设备使用；未同意的创作者作品不能传。这说明 UGC 图不是“订阅了就能任意多端分发”。[Wallpaper Engine Help − Workshop Agreement Addendum](https://help.wallpaperengine.io/en/mobile/workshop.html)
- **API 门槛**：Steamworks 的 `IPublishedFileService/QueryFiles` 官方文档列出 `key` 为必填的 Steamworks Web API 用户认证 key。认证文档说 Web API key 用于受保护方法，应保存在安全服务器端、不得分发给客户端。也就是说，桌面软件不能把 Steamworks key 硬编码进去让所有用户共用；想浏览工坊还要走 Steam 登录/拥有关系/后端，且下载内容的使用仍受创作者与 Valve 条款限制。[IPublishedFileService QueryFiles](https://partner.steamgames.com/doc/webapi/ipublishedfileservice)、[Steamworks − Authentication using Web API Keys](https://partner.steamgames.com/doc/webapi_overview/auth)
- **结论**：Wallpaper Engine 的“云端图库”是 Steam 生态内 UGC，对没有 Steam 账号体系、没有发行商资质和内容审核的本地小工具，复制门槛很高，也不适合当通用图片 API。

---

## 二、各壁纸软件实际用了什么

> 下表把“证据等级”写成：✅ 官网/商店/源码直接写明；◐ 官方只证实一部分或本次没有独立验证全部功能；❓ 只有第三方说法。  
> “未发现接公共图库”只表示查到的官方材料里没有这类证据，不等于绝对不存在未公开合作。

| 软件 / 平台 | 实际云端或素材来源 | 模式与关键一手证据 |
|---|---|---|
| **Wallpaper Engine**（Windows，付费） | **Steam 创意工坊**，社区上传的 Scene/Video/Web 等动态壁纸 | ✅ UGC 生态。官方称有数十万至上百万免费壁纸来自创意工坊；用户订阅，Steam 下载管理。不是接公共图库。[官网](https://www.wallpaperengine.io/en)、[工坊](https://steamcommunity.com/app/431960/workshop/) |
| **Lively Wallpaper**（Windows，开源，现 canonical 仓库 `lively-community/lively`） | **本地视频/GIF、网页、应用/游戏、Shadertoy URL**；另有**自营 Lively Gallery** | ✅ README 列的是本地/URL 类型；源码含 `Lively.Gallery.Client`，`App.xaml.cs` 把 GalleryClient 指向 `api.livelywallpaper.net/api/`，有 Google/GitHub 登录、搜索、下载、订阅；这更像自营 UGC 图库，不是 Wallhaven/Unsplash API。未找到官方 Steam 工坊集成；社区请求和第三方下载器不算官方支持。Gallery 当前各版本是否开放未独立验证。◐ [README](https://github.com/lively-community/lively/blob/core-separation/README.md)、[App.xaml.cs](https://github.com/lively-community/lively/blob/core-separation/src/Lively/Lively.UI.WinUI/App.xaml.cs)、[GalleryClient.cs](https://github.com/lively-community/lively/blob/core-separation/src/Lively/Lively.Gallery.Client/GalleryClient.cs) |
| **Microsoft Bing Wallpaper**（Windows，官方） | **Bing 首页每日图库**（自营栏目） | ✅ 微软下载中心/产品页直接说明；2026-11-04 仍在更新。App 由微软自己取图，个人使用受微软服务协议约束；不向第三方开放。[微软下载中心](https://www.microsoft.com/en-us/download/details.aspx?id=101202)、[官方产品页](https://bingapps.microsoft.com/apps/wallpaper) |
| **Bing Wallpapers**（Android，官方 Microsoft） | **Bing 首页近 10 年图库 + 每日自动更新 + Bing 图片搜索** | ✅ Google Play 开发者 Microsoft Corporation，1000 万+ 下载；微软第一方 App，不等于开放 API。[Google Play](https://play.google.com/store/apps/details?id=com.microsoft.bing.wallpapers&hl=en) |
| **Dynamic Theme**（Windows，第三方免费应用） | **Bing 每日图、Windows Spotlight 每日图、个人图片** | ✅ 官网与 Microsoft Store 描述一致：可看最近 Bing/Spotlight 图、自动保存、做壁纸/锁屏；没有列出 Unsplash/Pexels 等公共图库。Spotlight 是微软自家 Windows 功能，无发现对第三方开放的图库 API；Dynamic Theme 具体怎么取图未在官方说明中披露。[官网](https://dynamic-theme.app)、[Microsoft Store](https://apps.microsoft.com/detail/9nblggh1zbkw)、[Microsoft Learn − Windows spotlight](https://learn.microsoft.com/en-us/windows/configuration/windows-spotlight/) |
| **Backiee**（Windows / Android / iOS） | **自营壁纸站 + 用户投稿**（good2create 运营） | ✅ 官网 FAQ 说用户可上传、经审核后供人下载，版权仍归上传者/创作者，上传者授权 Backiee 在平台内展示分发；壁纸只供个人使用，未经版权人许可不得再分发/转售/商用。官网 Terms 也写用户可下载作个人非商业使用。官方 `robots.txt` 把 `/api/` 列为不允许抓取，未发现公开开发者 API 文档。❓ 第三方客户端有提到内部壁纸列表接口，但不能视为官方开放接口或授权。[官方 FAQ](https://backiee.com/faq)、[官方 Terms](https://backiee.com/terms-and-conditions)、[robots.txt](https://backiee.com/robots.txt)（官网 HTML 本次直连 403，见文末） |
| **WallpaperHub.app**（壁纸下载站/合集，非微软官方） | **编辑策展**：微软官方 Windows/Surface 壁纸、Bing 每日首页壁纸（近 90 天，整理为 4K）、创作者原创/改作 | ✅ About 写明由前微软员工 Michael Gillett 创建、现由 Gareth Smith 任主编；首页/合集页列 Surface、Bing Wallpapers、Windows 11、创作者等；页脚声明图片仅供壁纸使用（“provided for wallpaper use only”），版权归各自所有者/微软。未发现公开 API 或开发者条款；这更像人工策展的再发布网站，不是可调用的云图库。◐ [About](https://www.wallpaperhub.app/about)、[Collections](https://www.wallpaperhub.app/collections)、[首页页脚声明](https://www.wallpaperhub.app/) |
| **Wallpaper Hub / 壁纸之家**（Android/iOS，`wallpaperhubapp.com`） | ❓ 未核实其图源 | 这是另一款同名产品：官网 About 称由 Xiaoyao Apps（小遥互娱网络科技有限公司）制作，和 `wallpaperhub.app` 不是同一运营方；本次未找到它接入何公共 API 的一手证据，不应把两者合并下结论。[官方 About](https://wallpaperhubapp.com/about) |
| **WinDynamicDesktop**（Windows，开源） | **捆绑的 macOS 动态主题 + 社区在线主题（windd.info）+ 用户自制主题**；不接公共素材 API | ✅ README 说可选用捆绑 macOS 主题、浏览网上数百个主题、自己创建；免责声明写壁纸图不归作者所有而归 Apple；LocationIQ 仅用于把用户输入地点转经纬度。属于“主题包/社区分发”，和 Wallhaven 等不是一类。[GitHub README](https://github.com/t1m0thyj/WinDynamicDesktop/blob/master/README.md) |
| **Rainmeter**（Windows，皮肤平台） | **本身不是壁纸图库**；皮肤可通过 `WebParser` 下载网页/接口的任意图片再 `!SetWallpaper` | ✅ 官方文档：WebParser 的 `URL` 可读取网页，`Download=1` 可把图下载到本地，`FinishAction` 可执行 `!SetWallpaper`；官方还提醒访问太频繁可能被网站当攻击封禁。壁纸来源完全取决于第三方皮肤：可以写 Bing/Unsplash/Wallhaven/任意站点。论坛旧示例用了 `source.unsplash.com/random`，而该域名本次实测已 503，说明皮肤硬编码旧接口很容易失效。[WebParser 官方文档](https://docs.rainmeter.net/manual/measures/webparser/)、[Bangs − SetWallpaper](https://docs.rainmeter.net/manual/bangs/)、[论坛旧示例](https://forum.rainmeter.net/viewtopic.php?t=41218) |
| **Muzei**（Android，开源） | **内置 Featured Art 每日艺术画**（Muzei 自营策展后端，Google Play 说明感谢 WikiArt.org 及贡献者）+ My Photos 本地相册/单图；第三方插件通过 Muzei API 接入 | ✅ 源码中 Featured Art Worker 请求 `https://muzei.co/featured?cachebust=1` 并取 imageUri/title/byline/attribution 等，说明内置源走自家后端，不是 Wallhaven/Pexels。Google Play 描述称每日艺术由团队策展、得到 WikiArt.org 支持。官方仓库把 Unsplash 作为**示例插件**（`example-unsplash`，调 `api.unsplash.com`），不是内置默认源的必要证据；插件还有 Reddit 等，但各自独立且受各自平台条款约束。[GitHub README](https://github.com/muzei/muzei)、[FeaturedArtWorker.kt](https://github.com/muzei/muzei/blob/main/source-featured-art/src/main/java/com/google/android/apps/muzei/featuredart/FeaturedArtWorker.kt)、[Google Play − Muzei](https://play.google.com/store/apps/details?id=net.nurik.roman.muzei)、[example-unsplash](https://github.com/muzei/muzei/tree/main/example-unsplash) |
| **Zedge**（Android/iOS，个人化内容市集） | **自营创作者市集 UGC**：壁纸、动态壁纸、铃声等，创作者可选择免费/看广告解锁/付费，Zedge 抽成后与创作者分成 | ✅ 官方 Zedge Premium 页说创作者上传原创、保留所有权并授权 Zedge 分发，创作者拿净收入 70%；服务条款说 Submissions 仍归用户所有，用户授权 Zedge 使用分发，并允许订阅者为个人使用访问/保存/复制。是平台型 UGC，不是公共图库聚合器。[Zedge Premium](https://www.zedge.net/premium)、[Zedge Terms of Service](https://help.zedge.net/hc/en-us/articles/360028513632-Zedge-Terms-of-Service) |
| **元气桌面 / 元气壁纸**（Windows / Android / iOS） | **自营壁纸平台 + 用户上传 + 签约创作者（元气 UP/画师）+ AI 创作** | ✅ 官方隐私政策（更新于 2025-12-31）称由**北京灵豹智能科技有限公司**开发运营，用户可上传、展示、下载静态/动态壁纸，UP 主可上传原创/授权作品设付费壁纸并获收益；官方用户协议称提供网络存储空间，用户上传须原创或已授权，并禁止未经许可用爬虫抓取图片素材、禁止未经书面许可商业使用。❓ 未找到其接入第三方公共图库 API 的证据；官方定位就是自建内容库。[隐私政策](https://desk.cheetahfun.com/privacy/yuanqiwallpaper-privacy-cn.html)、[用户协议](https://desk.cheetahfun.com/privacy/yuanqiwallpaper-agreement-cn.html)、[官网](https://www.yuanqidesk.com/) |
| **飞火动态壁纸**（Windows / Android 等） | **自营平台 + 用户上传/分享**，含付费壁纸与会员 | ✅ 官网运营方为**合肥诺拉网络科技有限公司**；官方蒸汽平台商店页（2024-06-05 发行，开发者/发行商均为合肥诺拉）的版权声明说软件内提供的动态壁纸**均由软件用户自行上传及分享，版权归上传用户或合法权利人**，软件不拥有权利。官方付费协议说用户只获得软件内约定期限的使用权，不转让知识产权。❓ 未发现接公共图库 API。[官网](https://www.hfnuola.com/)、[官方蒸汽平台商店页](https://store.steamchina.com/app/1664490/_/) |
| **360 壁纸**（Windows / Android；仍在运营） | **自营壁纸库**（官方商店称 40 万+ 素材、60+ 分类） | ✅ 官网 `bizhi.360.cn` 本次访问正常；用户协议签约主体为**北京奇虎科技有限公司**，Microsoft Store 上架方为北京奇元科技有限公司，描述称提供 40 万+ 壁纸素材；协议还禁止未经授权抓取/复制/汇编其图片。❓ 未发现使用公共图库 API 的证据。**不是已停运产品**。[官网](https://bizhi.360.cn/)、[官方用户协议](https://browser.360.cn/se/screensaver/app/install/treaty.html)、[Microsoft Store 页面](https://apps.microsoft.com/detail/xpdfcd1w0jpqm3?gl=CN&hl=zh-CN) |
| **搜狗壁纸** | 状态与图源均未确认 | ❓ 只在第三方下载站/资讯看到“已停止运营/仅作历史参考”等说法，未找到搜狗官方停运公告；本次实测常见旧域名 `bizhi.sogou.com`、`wallpaper.sogou.com` 均 DNS 无法解析，而搜狗主站正常。因此只能记“旧站点不可达、疑似/据第三方已停服”，不能当一手确认的停运事实，也不能作为现役图源。 |

### Android 壁纸 App 的常见接法：有一手证据，但别把“有人这么做”当成“官方允许”

Android 的公开源码样本里，确实能看到以下四类做法；这是**样本观察**，不是市场占有率统计：

1. **微软第一方日更 App**：Bing Wallpapers（Microsoft Corporation）直接用 Bing 自家首页图库与搜索，普通第三方拿不到同样的“官方身份”。[Google Play](https://play.google.com/store/apps/details?id=com.microsoft.bing.wallpapers&hl=en)
2. **自建后端 / 社区上传 + 订阅或分成**：Muzei Featured Art、Backiee、Zedge、元气桌面、飞火，以及 360 壁纸等；靠自己的服务器做策展/审核/分发。这条路没有公共图库的 API 限制，但有运营成本与审核义务。
3. **开源/独立 App 混接公共 API**（真实存在的工程实践，但合规性参差）：
   - **Prism**（Android/iOS，Hash Studios，开源 BSD-3，仓库 2026-12-31 仍活跃）：README 写把 **社区投稿 + Wallhaven + Pexels** 放进同一信息流，支持上传、AI 生成、Pro 自动轮换等。✅ 这证明有应用同时接 Wallhaven 与 Pexels；但 README 没说明 Pexels 是否走其 API、是否获得 Pexels 特别许可，而 Pexels 现行 API 条款不接纳壁纸应用，因此只能作“实践样本”，不能当 Pexels 合规证明。◐ [Prism GitHub README](https://github.com/Hash-Studios/Prism/blob/master/README.md)
   - **Aura**（SysAdminDoc/Aura，Android，开源 MIT，2026-12 仍更新）：当前 README 写默认来源含 **Wikimedia Commons 精选图、Wallhaven、NASA APOD、Lemmy 社区**，可手动打开 **Bing、Pexels、Pixabay**；**Pexels/Pixabay 要用户自己在设置里填 API key**，Wallhaven key 可选（用于账号级功能），并支持自己的社区上传、本地媒体、自填 RSS/图库地址。README 还写发布版会清空开发 key 防止打包泄露；**Reddit 已停止读取，只保留旧收藏的署名**，Picsum 也只剩旧收藏署名。✅ 这是本次看到最直观的“Android 混接图库”样本；但 README 自述不等于已核验其 Bing/Reddit 获取方式或 Pexels/Pixabay 合规性，个人项目代码也不一定适配你的产品。[Aura README（main）](https://github.com/SysAdminDoc/Aura/blob/main/README.md)
   - **Resplash**（b-lam/Resplash，Android，开源，Unofficial Unsplash App）：README 写由 Unsplash.com 驱动、要自建 Unsplash 开发者账号/API key；Google Play 页面显示 100 万+ 下载、最后一次更新约 2025-05，并曾标榜自动换壁纸、也是 Muzei 3.0 图源。✅ 它证明“Unsplash + 自动壁纸”在 Android 社区真实存在过；但按 2026 年官方 API 指南，第三方壁纸应用属于被禁止的复制核心体验，所以这属于**历史实践与现行条款冲突**，不是可照抄的许可。◐ [Resplash GitHub README](https://github.com/b-lam/Resplash/blob/master/README.md)、[Resplash Google Play](https://play.google.com/store/apps/details?id=com.b_lam.resplash)
4. **Bing 日更的开源实现**：如 `youthlin/BingWallpaper` README 写直接请求 `www.bing.com/HPImageArchive.aspx` 取近 8 天 UHD 图，并注明仅供个人使用、不上架商店；Aura 也给 Bing 标 “No key”。这印证 `HPImageArchive` 是独立 Android 项目的事实标准，但如 Bing 一节所述，它不是微软正式 API，图片多为有版权图库素材，公开商用风险由接入者承担。◐ [youthlin/BingWallpaper README](https://github.com/youthlin/BingWallpaper/blob/master/README.md)、[Aura README](https://github.com/SysAdminDoc/Aura/blob/main/README.md)

**小结**：在 Android，看到“Wallhaven / Unsplash / Pexels API、Bing 日更、自建图库”都不奇怪；但一手规则显示，真正稳妥的只有自建库、微软第一方 App，或像 Wikimedia/NASA 自有公版内容这类有明确开放许可的来源。开源项目里出现某个 API，只能证明“技术上有人这样写”，不能证明该用法在 2026-12-31 仍被平台允许。

---

## 三、对 WallpaperChanger 这类本地轮换器的启示

WallpaperChanger 目前是“本地文件夹扫描 + 托盘轮换 + 原生自绘 UI”，没有账号、服务器和图库运营。接云端意味着产品边界从“本地工具”扩成“在线内容客户端”，应先看下面几件事，而不是先写 HTTP 请求。

### 1. 按“权利确定性”给来源排优先级

| 优先级 | 来源 | 为什么、怎么做更稳 | 要接受的代价 |
|---|---|---|---|
| **较稳，适合先研究** | **NASA APOD（新接口）**、**NASA Image Library**、**Wikimedia Commons** | 有可公开访问的正式接口/API；规则不专门排斥壁纸应用。APOD 只取 `copyright` 为空/NASA 公版或取得许可的条目；Wikimedia 按每图许可做署名/链接。 | APOD 每天约一张、可能不是横图或是视频；NASA 图片库需版权筛选和关键词搜索；Wikimedia 审美不统一、需过滤横图/分辨率/许可，且要合规 User-Agent、限速、缓存。 |
| **技术可行，需谨慎做成可选源** | **Wallhaven** | 有正式 API、无需 key 即可 SFW；可先做“用户主动粘贴/选择或手动更新”，默认 `purity=100`、只请求列表所需页、不批量下载、保留作者/原页链接。若要面向所有用户默认内置，先取得 Wallhaven/版权方对商业分发和缓存的许可。 | 45 次/分钟；NSFW 默认关闭；图片版权归上传者/原权利人，API 免费≠可商用；公开分发/付费/广告前必须做授权评估。 |
| **不建议内置为公共云图库** | **Unsplash / Pexels** | 条款明确排除第三方壁纸应用；Pexels 还暂停发新 key。若只是用户自己手动从官网下载到本地文件夹，那是用户自己的行为，和软件自动抓取是两件事；不要用“API 免费”包装。 | 无法期待 Production 审批/长期合规；硬接可能导致 key 被封、下架或被权利人投诉。 |
| **别默认内置，先问律师/取得书面许可** | **Pixabay**、**Bing 首页图/第三方 Bing 中转**、**DeviantArt**、**ArtStation** | Pixabay 限制长期热链、批量下载、独立壁纸分发；Bing 图片多为通讯社/图库版权且 MSA 限个人非商用，所谓免费 Bing API 都是非官方；DeviantArt 原作者不一定允许下载；ArtStation 禁止抓取。 | 即使技术上能跑，商用/对外分发有下架、索赔、封 key 风险；个人自用也要遵守平台和个人非商业范围，不能顺带把图再分发。 |
| **不要投入** | **Reddit 新接入**、**Steam 创意工坊**、**Lorem Picsum 当壁纸源** | Reddit 新公共 API 申请已停止且剩余访问 2027 结束；Steam 工坊需要完整 Steam 生态、账号关系和创作者同意；Picsum 是占位图服务且非壁纸库。 | 投入会很快遇到政策/接口失效；不是靠技术封装能解决。 |
| **完全不同的路线：自建/联营图库** | Backiee、Zedge、360、元气、飞火模式 | 若将来想做“内置精选云图库”，更现实的是自己采购/签约授权或做 UGC 平台，自建 CDN；可参考创作者分成、审核、版权声明。 | 需要公司/服务器/CDN/审核团队/支付与税务/隐私政策/侵权处理，远不只是接 API，也不适合作为当前本地小工具的顺手功能。 |

### 2. 针对当前架构的具体坑

- **没有后端就藏不住秘密 key**：Unsplash 要求 Secret 保密；Steamworks key 不得随客户端分发；Aura 发布版也选择清空开发 key。WallpaperChanger 是本地单文件应用，如果未来接要 key 的源，较现实的是“用户自备 key、只存本机”或另建代理服务；不要把开发者 key 硬编码进 exe。Pixabay/Pexels 用用户自己的 key 也只减轻泄露问题，不能绕过内容许可。
- **“热链、缓存、下载”是三种不同行为**：Unsplash 要热链且不让你把图复制到自己 CDN；Pixabay 反过来不许永久热链、又要求缓存 24h、又不许批量下载；WallpaperChanger 的轮换本质要把图存成本地文件再交给 Windows GDI+，这与“只展示热链缩略图”的 API 想象不同。接之前要逐家确认其 API 是否允许把返回图片落盘、缓存、长期保留。
- **NSFW/内容安全**：Wallhaven 的 `purity=100` 是 SFW-only；不要为“图更多”默认打开 Sketchy/NSFW，也不要把用户 key 的浏览设置当成全年龄过滤；Reddit 的 NSFW 子版更不能碰。UI 至少应把来源、是否仅 SFW、是否自动下载写清楚。
- **署名要留位置**：Wikimedia（BY/BY-SA 等）和 NASA 通常需要署名/来源；Unsplash、Pexels 的 API 规则即使许可本身不要求署名，API 接入也强制署名/品牌链接。WallpaperChanger 是极简本地 UI，需要提前设计“查看来源/作者/许可”的轻量入口，否则以后补会破坏现有手绘布局。
- **离线优先与失败降级**：在线源只是补充，断网/429/接口迁移（NASA APOD 今年就是例子；`source.unsplash.com` 也已 503）时，应继续轮换本地图库。不要把网络请求放到 UI 线程，不要因下载失败破坏现有 `last_applied=` 游标语义（这是未来实现时的注意点，本次不改代码）。
- **隐私与可撤销**：本地工具目前不联网；接任何云源都会新增出站请求，可能在请求中暴露 IP、系统语言/地区、用户选的关键词。若以后做账户/社区，还要有隐私政策、删除和投诉渠道。Reddit 甚至要求用户删帖后删除缓存并建议 48 小时内清理，纯本地轮换器很难可靠满足。

### 3. 如果以后真要加，建议的最小路线

1. **保持默认纯本地**，云源做成显式开启的可选页，不预置任何自带 API key。
2. 先评估一个“单图/日更型”公版来源（NASA APOD 新接口或 NASA Image Library），做“来源+版权字段+署名”展示，不承诺所有图可商用。
3. 再评估 Wikimedia Commons：必须带上产品名+联系方式的 User-Agent、按官方 2026 限速保守请求、缓存元数据、只显示许可允许商用的文件，并附作者/许可链接；侵权风险控制比抓 Bing 清。
4. Wallhaven 若要接，做成“用户自备 key / 手动选择或低频更新 / 仅 SFW / 尊重 45 次每分钟 / 不提供批量下载按钮”，并在公开发行、加广告或收费前完成授权确认；别把 NSFW key 当成高级卖点来规避内容风险。
5. 不把 Unsplash、Pexels、Reddit、ArtStation、Bing 内部接口、Steam 工坊写进近期路线图；Pixabay、DeviantArt 只有在取得明确许可或完成法律评估后再谈。

---

## 四、未能核实、时效变化与链接可访问性

### 还没核实或不能下绝对结论的点

- **搜狗壁纸是否正式停运**：官方停运公告没找到；官网旧域名 DNS 解析失败，第三方称已停止运营。标 ❓，本文不把它当成确认事实。
- **Backiee 是否有对外 API**：没找到官方公开 API/开发者文档；只见第三方客户端提到站内接口、官方 `robots.txt` 禁止抓 `/api/`。可确认“自营 UGC + 个人使用许可”，不能确认有可用的公共开放 API。
- **Lively Gallery 当前开放范围**：源码与代码路径确认有自营 Gallery 客户端与后端域名，但本次没有安装 Windows 客户端做 UI/账号实测；无法保证所有地区/版本默认显示。也未找到官方支持直接拉 Wallhaven/Unsplash 或 Steam 工坊的源码证据；社区下载器属第三方。
- **Pixabay 的壁纸灰区**：条款文本明确禁止独立再分发并点名 wallpaper；但“纯个人本地软件展示自己 API 拉回的图”是否落入该定义，是法律适用问题，本文只做文本提醒，不能替你保证合规。
- **Pexels 在 Prism 中的实际授权**：只确认 Prism README 自述用了 Pexels；没确认它走的是哪个版本的 API、有无特殊合作，不能反推 Pexels 已允许壁纸 App。
- **Bing `HPImageArchive` 的长期稳定性/官方支持程度**：实测能访问，微软旧 GitHub 样本有引用，但无正式 API 文档、无 SLA；不能称“完全无官方痕迹”，也不能称“微软正式开放 API”。第三方 Bing API 只列了样本，未审计其隐私/版权/持续运营。
- **NASA APOD 新 WordPress 接口的限速/配额**：实测免 key 200，官方数据明确旧接口迁移/下线；新接口独立限速说明本次未查清，旧 `api.nasa.gov` key 限速不直接套用。
- **各 Android 开源项目当前运行状态与合规性**：Prism、Aura、Resplash 的 README/商店页为各自自述；未逐一构建运行，也未核验其每个 provider 的 key、许可与平台审批。Aura README 更新于调研前不久（Reddit 已停读），更说明移动端图源会随政策快速变化。
- **不代表行业占比**：本文是定向案例与一手材料调研，不是对全部壁纸软件的市场统计；“主流是自营/UGC”是基于覆盖到的代表性产品得出的模式判断。

### 链接可访问性记录

- **2026-12-31 全量检查结果**：文中 **110 个 Markdown 链接**用自动脚本以普通浏览器 UA 发起 GET（允许重定向）：**93 个最终返回 HTTP 200，17 个返回 HTTP 403**。两个 GitHub 页面在 8 并发批量检查时曾短暂 429，间隔后单独复测均 200，故计入可访问。链接内容以当时页面为准，条款可能更新。
- **Backiee 官方 HTML/robots（403，共 3 个引用链接）**：`faq`、`terms-and-conditions`、`robots.txt` 脚本直连均 403（`about`、`application` 也 403，疑似 Cloudflare/反爬）；官方 FAQ、Terms、About、robots 文本是通过搜索索引读取到的官方页面内容。❓ 没绕过反爬，不把 403 当成页面不存在。
- **Unsplash 官方文档（1 个，403）**：`unsplash.com/documentation` 直连 403；但 `help.unsplash.com` 下的官方 API Guidelines、热链、下载、署名、额度和 License FAQ 等 7 个页面均直连 200，正文与额度说明由这些官方页面及官方文档索引核读。
- **Pexels 官方页面（3 个，403）**：`pexels.com/api/documentation/`、`pexels.com/api/`、`pexels.com/license/` 脚本直连 403；其官方 Help Center 的额度文章（含“wallpaper apps 不符合资格”“额度提升暂停”）直连 200，API 文本、“新 key 发放暂停”、License 条款由官方页面的搜索索引核读。
- **Pixabay 许可/条款（2 个，403）**：`service/license-summary/`、`service/terms/` 直连 403；`pixabay.com/api/docs/` 直连 200，许可摘要与 Terms 正文由官方页面索引核读（Terms 标注更新于 2026-10-20）。
- **Bing 官方产品页（1 个，403）**：`bingapps.microsoft.com/apps/wallpaper` 直连 403；Microsoft Download Center（版本/日期）、Microsoft Support（每日图下载限制）、Microsoft Services Agreement PDF 均直连 200，官方产品页文案由索引核读。
- **Reddit Help 普通网页（4 个，403）**：Changelog、Responsible Builder Policy、Data API Wiki、Developer Platform 四页直连 403；正文通过 Reddit 官方 Help Center 的公开 JSON 接口（`support.reddithelp.com/api/v2/help_center/en-us/articles/<id>.json`）取得，返回 200 且含更新日期。`redditinc.com/policies/data-api-terms` 直连 200。
- **DeviantArt 官方协议（2 个，403）**：`www.deviantart.com/about/policy/api`、`/about/policy/service` 直连 403（CloudFront 拦截机器请求；开发者门户也 403）；其官方 ReadMe 文档站 `deviantart.readme.io` 的 5 个引用页均直连 200，条款正文由官方页面索引核读。引用时保留官方 URL，未把 ReadMe 当成第三方测评。
- **Rainmeter 官方论坛（1 个，403）**：`forum.rainmeter.net/viewtopic.php?t=41218` 直连 403，仅作为社区旧脚本示例；核心结论由直连 200 的两页官方文档（WebParser、Bangs）支撑。
- **特意保留的反面例证**：`source.unsplash.com/random/1920x1080` 实测 **HTTP 503**；`bizhi.sogou.com`、`wallpaper.sogou.com` DNS 无法解析；`api.nasa.gov/planetary/apod` 旧接口本次两次超时，均与正文标注一致，不是推荐入口。
- **链接读取方式说明**：对 403 的官方页面，我没有绕过访问控制；正文引用的是搜索引擎已收录的官方页面内容，并结合同站可直接访问的官方页面/官方 JSON 交叉核对。无法直接访问的页面已在正文及本节标清；如未来出现 403、429、地域限制或改版，以对方最新条款/官方帮助中心为准。
