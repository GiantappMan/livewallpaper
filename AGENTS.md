# AGENTS.md

面向在本仓库工作的 AI 编码代理与协作者的项目约定。巨应壁纸3（v3）：C# WPF(net462, x64 专用) + WebView2，前端为 `src/giantapp-wallpaper-ui-3_0`（Next.js 14 静态导出）。

## 构建与打包

- 调试：仓库根 `bun dev`（前端 dev server + 自动补 mpv + 启动 Debug 客户端）；`bun dev --web` 只起前端
- 打包：**唯一入口是 `powershell -File src/build/compile.ps1`**（前端 → mpv → dotnet publish → Inno Setup），脚本内每步校验退出码与产物完整性，失败即非零退出。不要手工分步绕过它；确要分步时必须逐步校验退出码（管道 `| tail` 会吞失败，曾导致空 UI 变砖包），且前端产物完整性以 `Client/Assets/UI/zh.html` + `_next/` 存在为准
- 临时/验证产物（回读副本、日志）一律放系统 Temp，**绝不放 `src/build/publish`**（Inno 递归打包该目录，曾把 42MB 自我拷贝打进安装包）
- 提交/推送前删除构建产物里的前端 bundle（Mimosa 扫描器会对 `Client/Assets/UI/_next`、`Client/bin/**/Assets/UI` 误报高危拦截提交）：
  `Client/Assets/UI/_next`、`Client/bin/{x64,Release,Debug}/.../Assets/UI`

## 版本与发布

- 版本号：`Client/Client.csproj` 的 `<Version>`（语义版本，source of truth）+ `Client.App/Package.appxmanifest` 的 `Identity Version`（数值四段）
- 发布：用全局 `giantapp-release` skill，按仓库根 `.release.json`（product=wallpaper3，CF+双通道+GitHub Release）执行；清单发到 `releases.giantapp.cc/wallpaper3/`
- 国内分发：`releases.giantapp.cn`（腾讯云 EdgeOne）与 `.cc` 同一 R2 源的国内加速入口，边缘会缓存旧清单且缓存 key 忽略查询参数——`.release.json` 的 `postRelease: ["src/build/purge-cdn.ps1"]` 已配发布完成后自动刷新清单 JSON。前置：本机 `pip install tccli` + `tccli configure` 配置腾讯云密钥（凭据只存 `~/.tccli`，脚本与仓库对密钥零接触）
- 应用内更新检测：`Client/Apps/UpdateService.cs`，启动 10 秒后自动检查 + 设置页手动检查，自动下载，下载完弹窗安装；微软商店版（`UWPHelper.IsRunningAsUwp()`）检查更新 = 打开商店详情页，永不引导下载安装包
- 商店发布待办（完成后删除）：下次发布微软商店时，按 `.agents/skills/giantapp-store-release/SKILL.md` 的「下次发布待办」替换第 4、5 张商店截图并同步多语言（素材位于本机 `%USERPROFILE%\.giantapp-release\store-pending-assets\`）

## 提交纪律

- **慎用 `git add -A`**：会把用户本机未提交的改动一并扫进提交（曾把用户改到一半的版本号 3.0.0→3.1.0 带进不相关提交）。逐个文件 add，或提交前 `git diff --cached` 逐项确认
- 构建/打包产物不入库：`Assets/UI`、`Assets/Players/Mpv`、`bin`、`src/build/dist`、`src/build/publish` 均已 ignore
- 远端：`github`、`gitee`、`gitcode` 三端。未获用户指示时不要擅自 push/发布；**只要用户要求 push，直接三端（`github`、`gitee`、`gitcode`）同步推送，不要再单独询问是否推镜像**

## 已知坑

- Google Fonts 不可达：前端字体已自托管（@fontsource/inter），**不要**引入 `next/font/google`
- 前端静态导出没有 `index.html`：发布版启动地址是 `/{lang}.html`（AppService.ShowShell），新增语言记得同步语言页
- 仅支持 64 位：所有 csproj 已强制 `PlatformTarget=x64`，不要移除
- dev server 多开互踩：起 `next dev` 前先确认 :3000 没有残留实例；`bun dev` Ctrl+C 后 `stopWeb()` 只杀直接子进程，`bun x next dev` 进程树会残留（bun→next→node 数层），下次起不来先 `tasklist` 查残留树并 `taskkill /T /F` 整树清掉
- **Bun 1.4.x Windows bug：async 函数里 `await Bun.file(缺失文件).text()` 会让进程静默 exit(0)**（ENOENT 不走 reject，try/catch 兜不住；顶层 await 不受影响）。`scripts/` 下的脚本文件 IO 一律用 node:fs（`readFileSync`/`writeFileSync`），不要用 `Bun.file`/`Bun.write`；曾导致 `bun dev` 停在「mpv 已就绪」后静默死亡、客户端永不启动
- **社区登录在调试版必失败，不是 bug**：SameSite 按站点（eTLD+1）判定。Debug 壳加载 `http://localhost:端口`（`#define DEBUG_LOCAL`），对 hub iframe 里的 `wallpaper.giantapp.cn` 是真跨站，会话 Cookie 一律不携带 → 登录无效；正式包壳是 `https://client.giantapp.cn`，与社区站同属 giantapp.cn 站点 → Cookie 正常、登录正常。用户问"社区怎么又登不上"时先确认是不是 Debug 包；测登录相关改动必须打正式包，或临时把 `ShowShell` 指到线上 `client.giantapp.cn`（测的是线上界面）。GitHub 授权页另有 X-Frame-Options 禁止 iframe 嵌套，跨站 iframe 里必现"github.com 拒绝连接"
- **镜像 Release 页面地址两家格式不同，不能照搬**：Gitee 是 `gitee.com/<owner>/<repo>/releases/tag/<tag>`，GitCode 是 `gitcode.com/<owner>/<repo>/releases/<tag>`（**没有** `tag/` 段，多写会打开「页面找不到或无权限」）。两家接口都不返回页面地址，`upload-mirror-releases.ps1` 只能按格式拼；也没法用 HTTP 校验——GitCode 对任意路径都返回同一份 HTTP 200 的页面壳，Gitee 对非浏览器客户端一律 302。所以汇报里的镜像地址必须用浏览器打开确认过再给用户，改脚本里的地址格式后同样
- **mpv 依赖随包 `vulkan-1.dll` 与 PowerShell 管道早停坑**：`shinchiro` 自 2026-08 起改为动态链接 `vulkan-1.dll`（静态导入 Vulkan 1.1 符号 `vkGetPhysicalDeviceProperties2`），老显卡缺该 DLL 或仅为 1.0 会在进 `main()` 前直接弹窗崩掉——`Assets/Players/Mpv/` 必须与 `mpv.exe` 同目录保留 LunarG x64 `vulkan-1.dll`（`download-mpv.ps1` 自动补齐，打包校验不可移除）。另在 PowerShell 5.1 中校验 `mpv.exe` 退出码时不要接 `| Select-Object -First 1`（早停管道会让 mpv 返回 `-1`），先 `Out-String` 读完再取首行
