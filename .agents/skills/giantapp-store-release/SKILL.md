---
name: giantapp-store-release
description: 巨应壁纸3（livewallpaper_v3）微软商店 MSIX 发布与 Store 一览多语言优化——构建 .msixupload、Partner Center 网页提交/上传包/改资料/导入导出多语言 CSV/提交认证的实操流程与坑。用户说「发布到微软商店」「商店包」「提交商店认证」「优化商店资料 / 多语言商店一览」或需要操作 Partner Center 时使用。
---

# 巨应壁纸3 微软商店发布（MSIX + Partner Center 浏览器）

本仓库商店应用的产品 ID 见 `README.md` 的商店链接 / `src/build/publish-store.ps1` 的 `$ProductId`（下文用 `<productId>` 表示）。发布细节也在 `docs/1.开发.md` 的「发布」一节；本 skill 只补充实操经验和浏览器/Partner Center 的坑。

## 下次发布待办（完成后删除）

- **替换商店桌面截图第 4、5 张**：待替换图片已存放在本机 `%USERPROFILE%\.giantapp-release\store-pending-assets\`：
  - 简体中文（`zh-cn`）：`zh_04_performance_bento.png`（第 4 张）、`zh_05_opensource_global.png`（第 5 张）
  - 英语（`en`）：`en_04_performance_bento.png`（第 4 张）、`en_05_opensource_global.png`（第 5 张）
- **同步多语言**：在 Partner Center 新提交中分别替换 `zh-cn` 与 `en` 的桌面截图 #4、#5 并保存，再导出最新 CSV，将新生成的资源 URL 同步到 `zh-hant`（复用 `zh-cn`）及其余 17 种语言（复用 `en`）并导入校验。
- **收尾清理**：提交完成后删除本节与 `AGENTS.md` 中对应的待办条目，并清理 `%USERPROFILE%\.giantapp-release\store-pending-assets\`。

## 安全红线（公开仓库）

- **绝不写入仓库**：账号邮箱、Entra 租户域名/ID、Seller ID、提交/列表/资源等内部 ID、Cookie/token、本机带用户名的绝对路径；文档与脚本一律用 `<productId>`、`<submissionId>`、`<languageCode>` 等占位符。
- 凭据只从环境变量或密钥服务读取；不要贴到聊天/日志/提交信息里。
- 临时文件（导出的 CSV、下载的截图、日志、中间脚本）放系统 Temp 或 `.zcode/tmp/`（已 ignore），不要放进 `src/build/publish`、`src/build/store-dist` 之外会入库的目录。
- 商店导出的 CSV 内含 Partner Center 内部列表/资源链接和你说过的所有语言文案，按内部资料处理。

## 1. 版本与构建

- `Client/Client.csproj` 的 `<Version>` 必须是**正式版** `x.y.z`（不能带 `-alpha` 等 `-` 后缀）。
- `Client.App/Package.appxmanifest` 的 `Identity Version` 必须是 `x.y.z.0`——商店要求包版本第四段恒为 0；只改第三段来递增版本。已保留的 Product Name 只能从 Partner Center 预留名（`reservedTitleSelect` 选项）里选。
- `Client.App/Client.App.wapproj` 的 `TargetPlatformMinVersion` 必须是 `10.0.17763.0`：MSBuild 只有在 MinVersion ≥ 10.0.17200 时才产出 `.msixupload`，否则是 `.appxupload`（`msstore` CLI 不识别；`.msixupload` 也被商店要求）。副作用：商店版最低支持 Windows 10 1809（Inno 安装包不受影响）。
- 构建入口：`powershell -ExecutionPolicy Bypass -File src/build/compile-store.ps1`
  - 流程：前端 `pnpm i` + `build:client` → mpv 检查/下载 → `msbuild Client.App.wapproj -restore -p:Configuration=Release -p:Platform=x64 -p:UapAppxPackageBuildMode=StoreUpload -p:AppxBundle=Always -p:AppxPackageSigningEnabled=false` → 校验产物 → 复制到 `src/build/store-dist/`（已 gitignore）。
  - 产物未签名；商店会重签。
  - 脚本内置校验：包名/大小、包内 `AppxManifest.xml` 的 Identity/Version、`Client/Assets/UI/zh.html`、`Client/Assets/UI/_next/*`、`Client/Assets/Players/Mpv/mpv.exe`、无 `.Debug.` 框架依赖。
- **构建前必看**：仓库提交前会清理构建产物里的前端 bundle（`Client/Assets/UI/_next` 和 `Client/bin/**/Assets/UI`）。如果工作区里 `_next` 刚被清掉，`compile-store.ps1` 必须先重新构建前端（不要用 `-SkipFrontend`），否则打出的包 HTML 在但 JS/CSS 全空 = 变砖包。
- `pnpm i` 可能改动 `pnpm-lock.yaml`（配置/pnpm 版本差异）；与本次改动无关就 `git checkout --` 还原，别混进提交。
- 新增/修改带中文的 `.ps1` 用 **UTF-8 BOM** 保存，否则 Windows PowerShell 5.1 解码乱码。
- 包的版本号/文件名来自 csproj 与 manifest：`Client.App_<x.y.z.0>_x64_bundle.msixupload`。

## 2. 提交路径

### A. Microsoft Store Developer CLI（`publish-store.ps1`）

- `src/build/publish-store.ps1` 读取环境变量 `MSSTORE_TENANT_ID` / `MSSTORE_SELLER_ID` / `MSSTORE_CLIENT_ID` / `MSSTORE_CLIENT_SECRET`（或本机已保存的 msstore 配置），调用 `msstore reconfigure` 校验后用 `msstore publish <包> -id <productId> -rp` 提交。`-NoCommit` 只建草稿。
- CLI 安装：`winget install --id 9P53PC5S0PHJ --source msstore`（MSIX 打包版，配置被重定向到 `%LOCALAPPDATA%\Packages\Microsoft.MicrosoftStoreCLI_*\LocalCache\Local\Microsoft\MSStore.CLI`）。
- **常见阻塞**：交互式 `msstore reconfigure` 必须用 Partner Center 关联的 Entra 租户工作账号（`*.onmicrosoft.com`）登录；用个人 Microsoft 账号（MSA）会报 `Error while retrieving Organization.`（`-v` 可见 WAM 错误）。若忘记工作账号/租户创建报 `715-123280`（微软注册/风控后端拦截），不要卡在这里：直接走 B 的 Partner Center 网页提交，API 脚本留着以后用。

### B. Partner Center 网页（浏览器）

- 用你自己的浏览器登录 Partner Center（个人号即可，能正常提交/改资料）；需要让 AI 操作时用 ZCode 内置浏览器，由用户在该 pane 登录（会话独立，AI 无法代输密码/MFA）。
- 页面结构：
  - 应用概览 `/zh-cn/dashboard/products/<productId>/overview`
  - 当前提交草稿 `/zh-cn/dashboard/products/<productId>/submissions/<submissionId>/...`（程序包、Store 一览、定价等）
  - 语言管理 `/.../managelanguages?producttype=app`
  - 单个语言列表 `/.../listings?languageid=<id>&languagecode=<code>`
- 概览状态：`产品更新: 正在草拟(...)` = 草稿可编辑；`正在认证(...)` = 已提交认证（按钮变「取消认证」）。页面刚加载时按钮/状态可能有几秒延迟，**别重复点**，等待/刷新确认。
- 「提交进行认证」无二次确认，点击后播放校验，几秒到十几秒后变为「正在认证」。如果之后发现漏改：概览页点「取消认证」→ 确认弹窗点「是」→ 回到草稿，改完重新提交（已在提交流程中，可重复）。
- **包上传**：应用概览 → 程序包页面（`.../submissions/<id>/packages`）拖入或 browse 选本地 `.msixupload`，等包行出现版本号且 `Validated`，再 `Save`。内置浏览器（IAB）高层的文件选择器不支持本地文件，二进制 `.msixupload` 这一步需用户手动在可见浏览器/自己的浏览器里传（AI 不要假称上传成功）。
- **提交前检查**：概览所有分区为「完成 / 未更改 / 已更新」，程序包出现新版本 `Validated`，Store 一览为「已更新」，「提交进行认证」按钮 enabled；`Store 一览` 只要还有一个语言「未完成」，整体就是「未完成」，提交按钮可能禁用或校验失败。

## 3. 浏览器自动化要点（Partner Center 是 Angular + 自定义元素）

- 自定义标签：`he-button`、`he-select`、`he-option`、`he-input` 等，大量 **shadow DOM**，点击/填值要按下面的方法，不能靠 `document.querySelectorAll('button')` 一把梭。
- **定位点击**：有的 `he-button` 用 Playwright 的 `locator.click()` 会超时（即使 force 也超时）。用页面内脚本递归遍历 shadowRoot 找 `textContent.trim()` 匹配的元素并调 `.click()`（或找最近的 `he-button, button, a` 再点）。普通 `<a>`/`<button>` 可正常点。
- **导航慢**：`tab.goto()` 可能 10s 超时，但页面其实已在加载；catch 住超时后先 sleep 5–8s，再查 `location.href` / `document.title` / `document.body.innerText` 确认到位，别浪费时间重试。
- **读页面**：`document.body.innerText` 做就绪/状态判断；文本框的值要读 `textarea.value`/`input.value`（part 属性/ID 见第 4 节）。
- **设置普通输入**：用原生原型 setter 写值，再依次 dispatch `input`、`change`、`blur`，Angular 才会更新 form model：
  ```js
  const setter = Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, "value").set;
  setter.call(el, value);
  el.dispatchEvent(new Event("input", { bubbles: true }));
  el.dispatchEvent(new Event("change", { bubbles: true }));
  ```
- **`he-select` 产品名称**：`#reservedTitleSelect`，展开的选项是 light DOM 里的 `<he-option value="...">`；用脚本找 `value`/文本匹配的 `he-option` 调 `.click()` 即可选中（可查 `sel.value` 确认）。
- **`he-select` 多选自由输入（关键词）**：真实输入/移除按钮点击后组件 value 会变，但 **Angular 父表单不会更新**，直接点保存会恢复旧关键词。改关键词要用第 4 节的保存载荷补丁。
- **行内编辑现有列表**：UI 填 textarea/input + 「添加其他项目」按钮补 features 到 10 条 → 点 `button[name="save_button"]` 保存（会跳回概览）；保存后用重新打开列表页验证，别相信保存后内存里的值。
- **CSV 导入自动上传**：`导入列表` 对话框有隐藏 `<input id="listing-import-filename" accept=".csv">`（另一个 `#listing-import-folder` 是文件夹）。IAB 不支持文件选择器，但可在页面里构造 `File([csvText], "xxx.csv", { type: "text/csv" })` + `DataTransfer` 赋给 `input.files` 并 dispatch `change`；读取本地 CSV 的内容经 `fs` 传入页面。导入会显示「正在导入」→「正在保存 N 种语言(共 M 种)」，串行慢（每语言数秒到十几秒）；**保存期间不要导航/点别的**，等它自己结束（可能要几分钟）。
- **导出 CSV**：概览「导出列表」实际是可点的 `<a>` 文本节点，点后下载到用户 `Downloads/`（先出 `.tmp`，完成才重命名成 `listingData-<productId>-<submissionId>.csv`）；等重命名完成再解析，别拿旧文件冒充新导出。
- **文件/截图替换**：现有截图是 Partner Center 内部资源 URL，不要写进仓库；新语言可复用英语/简中列的资源 URL 实现共享。换新截图需本地上传，IAB 无法自动化，交给用户或只在有真实文件时通过文件夹导入。

## 4. Store 一览多语言编辑实战

### 语言管理

- 概览 → Store 一览 → `添加/删除语言` → 页面里「管理其他语言」按钮（`he-button`，用脚本 `.click()`）。
- 弹窗「添加语言」有 829 个语言/区域 checkbox（`label` 包 `input`），用脚本按 `label.innerText.trim() === 目标名` 找 `label.control.click()`；点底部「更新」关闭弹窗，再点页面「保存」。
- 新增语言的状态是「未开始」，必填：产品名称 + 说明 + 至少一张截图；补全后状态变「完成」。整体「Store 一览」在所有语言都「完成」后才可能「已更新」。

### 导出 CSV 结构

表头：`Field, ID, Type (类型), default, <语言代码列...>`；行数固定约 453，大部分是空占位字段。需要填的字段：

- 文本：`Title`（只能选预留名）、`ShortTitle`、`ShortDescription`（≤270 字符）、`Description`（≤10000）、`ReleaseNotes`、`DevStudio`、`CopyrightTrademarkInformation`、`Feature1..20`（各≤200 字符，建议 10 条）、`SearchTerm1..7`（每个≤40 字符，**全部关键词合计≤21 个空格分隔的词**）、`DesktopScreenshotCaption1..5`。
- 资源：`DesktopScreenshot1..5`、`StoreLogo300x300`（Type 为「相对路径或 URL」；新语言可以把现有英语/简中列 URL 复制过去）、`OverrideLogosForWin10`（`False`）。
- 用 `utf-8-sig`（BOM）+ CRLF 读写，保留列顺序和字段 ID；导入前用脚本校验所有长度/词数。

### 导入/保存的坑（必看）

1. **CSV 导入不会更新已有基础语言**（如英语、简体中文）：它们行状态本来就是「完成」，导入后仍显示完成但内容还是旧的！必须单独重新打开列表页核对；不对就手工改（见下）。
2. **导入可能中途失败/部分保存**：页面的「正在保存 20 种语言(共 20 种)」可能在 20/20 循环或停住；实际只保存了一部分语言，甚至把某个已保存语言的文本字段清空。导入完成后**必须**打开 `managelanguages` 页面逐个看状态，再导出新 CSV 对比每个语言列是否齐全。缺的/被清空的单语言改回即可。
3. **新语言关键词等由 CSV 导入正常生效**，但基础语言的旧关键词不会被 import 改掉。
4. **基础语言手工编辑**（在 `.../listings?languageid=..&languagecode=..` 页面）：
   - 字段元素：`#description-required`、`#releaseNotes`、`#shortTitle`、`#shortDescription`、`#trademark`、`#devStudio`、`#feature-0..9`（不足 10 条点文本为「添加其他项目」的 `he-button` 直到 `#feature-*` 数量 = 10）；保存 `button[name="save_button"]`。
   - 用第 3 节的原生 setter + input/change 事件写入；保存后页面跳回 overview，重新打开核实。
   - 现有 `he-select[multiple][freeform]` 关键词组件不要依赖 UI 保存；请用下面补丁。
5. **修关键词的保存载荷补丁**（当 UI 编辑不持久时）：
   - 打开目标语言列表页，在页面装一个 XHR 拦截器，记录 `POST/PUT` URL 含 `/listings` 且方法 `POST` 的请求体（保存请求是 `product/api/nonjaguarlistings/products/<productId>/submissions/<submissionId>/listings`，相对 `document.baseURI`，认证靠同源 cookies）；点一次保存后会跳回 overview，把请求体存进 `localStorage` 再读。
   - 解析请求 JSON：该语言的列表字段在 `listingModels[0].listing`（`description`、`shortDescription`、`features` 等），关键词在 `commonListing.keywords`（数组）和 `commonListing.allKeywords`（`;` 拼接）。
   - 修改 `commonListing.keywords` / `allKeywords` 为目标词（保持 ≤7 个、每个 ≤40 字符、总词数 ≤21），把同一份 JSON 原样 `fetch` POST 回 `<new URL(记录URL, document.baseURI)>`（`credentials: "include"`、`Content-Type: application/json`）。返回 200 空响应即成功；重新打开该语言列表页确认 `he-select[freeform].value` 已变。
   - 之前把同样的 POST 载荷用于任意字段修正也有效，但优先用 UI 避免丢失未见的字段。
6. **截图/说明**：新语言的截图从英语（繁中用简中）列复制内部资源 URL 是有效的；`DesktopScreenshotCaption1..5` 导入对新语言生效，基础语言可能仍为空（可选，不影响完成）。截图本身仍是旧版界面时，认证/发布不受影响，但转化会打折，记录给用户后续换新图。

### 优化内容模板（本应用）

- 去掉旧简介「测试版 / bug 多」字样；短描述 ≤270 字符，突出视频/GIF/图片动态壁纸、免费开源、社区库、播放列表、多屏、23 种语言。
- 描述开头一句产品定位 + 10 条左右真实功能 bullet + 结尾场景总结 + 开源 GitHub 链接。
- 功能点（不要写未实现功能）：视频/GIF/图片壁纸、硬件解码播放、社区壁纸库浏览/搜索/下载、播放列表（顺序/随机/定时切换、单项时长）、多显示器独立壁纸 + Fill/Fit/Center/Span/Stretch/Tile、遮挡检测暂停（含忽略列表）、音频音量/静音/来源、开机启动/最小化启动、深色/浅色/系统主题、23 种界面语言（含 RTL 希伯来语）、稳定/预览双通道应用内更新、免费开源。
- 关键词按语言写本地搜索词（如英：`live wallpaper`、`video wallpaper`、`wallpaper engine`、`dynamic wallpaper`、`gif wallpaper`、`desktop wallpaper`、`Giantapp`），别用重复大小写词凑数。
- ReleaseNotes 写本次实际变更；版本升级跨度大时概括「新 UI + 23 语言 / 社区窗口 / 应用内更新 / 遮挡忽略 / 稳定性修复」。
- 常见目标语言（本仓库已配 20 种）：zh-cn、en、zh-hant、ja、ko、de、fr、es、pt、ru、it、ar、hi、id、tr、vi、th、pl、nl、he。各语言主体用简体/英文保留开源仓库链接 `https://github.com/GiantappMan/livewallpaper`。

## 5. 收尾核验清单

1. 重新导出最新 CSV，等 Downloads 里 `listingData-*.csv` 重命名完成后解析：
   - 每个语言列 `Title`、`ShortDescription`、`Description`、`ReleaseNotes`、`DevStudio`、`CopyrightTrademarkInformation` 非空；
   - `Feature1..10` 非空；`DesktopScreenshot1..5` 非空；`SearchTerm1..6/7` 非空（按语言有 6 或 7 个）；
   - 抽查基础语言 `ShortDescription` / `SearchTerm1` 是新值（防止 import 没更新旧语言）。
2. 打开 `managelanguages` 页面：所有语言「完成」；概览 Store 一览「已更新」，程序包新版本 `Validated` 且「已更新」。
3. 点「提交进行认证」，等待状态变为「正在认证」并出现「取消认证」，刷新确认仍保持。
4. 告知用户：认证通常数小时、最长 3 个工作日，通过后商店自动/按发布设置上线；若被拒按认证报告修。
5. 清理临时文件（`.zcode/tmp` 等不入库），确认 `git status` 只剩预期改动；本次要提交的脚本/版本/文档改动逐个 `git add`（别 `git add -A`），提交前删构建前端 bundle 避免扫描误报。
