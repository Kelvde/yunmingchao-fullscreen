# 云鸣潮全屏版

Windows 10/11 x64 的云·鸣潮原生无边框全屏启动器。内嵌系统自带的 Microsoft Edge WebView2 Runtime，不调用外部浏览器、无标题栏/边框、无“按 Esc 退出全屏”提示，登录信息保存在本机。

> 非官方社区客户端。云·鸣潮 游戏画面、音频与相关商标版权归库洛游戏（Kuro Games）所有；本程序仅为桌面全屏加载器。

## 下载（成品在 GitHub Releases，不只是源码）

请到本仓库的 **Releases** 页面（右侧 Release 区域 / `Releases` 标签）下载编译好的成品：

| 文件 | 适用场景 |
| --- | --- |
| `YunMingChaoFullscreen-Setup-<版本>.exe` | **安装器（推荐）**。图形安装向导，可选目录、桌面快捷方式、开始菜单和系统卸载项，无需管理员权限 |
| `YunMingChaoFullscreen-Portable-<版本>-win-x64.zip` | 免安装压缩包，解压后双击 `云鸣潮全屏版.exe` 即可运行 |
| `YunMingChaoFullscreen-<版本>-win-x64.exe` | 单文件绿色版，拷到任意文件夹双击运行 |

需要系统安装有 Microsoft Edge WebView2 Runtime（Windows 11 以及大多数 Windows 10 均已自带；若未安装，程序会提示下载安装官方 Runtime）。

## 使用

1. 安装器版：双击安装器 → 选择安装位置 → 点击“立即安装”。免安装版：直接双击 `云鸣潮全屏版.exe`。
2. 首次在页面内登录云·鸣潮（手机验证码 / 账号密码）。
3. 登录数据（Cookie、localStorage、IndexedDB、密码自动填充）保存在 exe 同目录的 `YunMingChaoData\UserData`（若安装了固定 DataRoot 注册表项则使用该路径；不可写时回退到 `%LOCALAPPDATA%\YunMingChaoFullscreen`），**全部留在本机，不上传到任何第三方**。
4. 退出：主窗口按 `Alt+F4`，或右键托盘图标 → `退出（保存登录）`。
5. 弹窗子窗口（如 QQ/微信授权登录、支付等 `window.open` 打开的页面）：以可见全屏子窗口打开并共享登录 Cookie；在子窗口上按 `Alt+F4` 只关闭子窗口并切回主窗口。
6. 页面卡死：托盘右键 → `重新连接云·鸣潮`（刷新当前页面，不会强制跳回首页；对局中慎用）。
7. 卸载：Windows 设置 → 应用 → 已安装的应用 → 卸载；卸载时会询问**是否保留登录数据**。

## 功能

### 真全屏而非普通窗口

- `FormBorderStyle=None` + 铺满主屏物理分辨率，激活时覆盖任务栏，失焦（Alt+Tab）让出置顶。
- 单一原生 WinForms + `CoreWebView2Controller` 宿主，无地址栏、标签栏、菜单栏、状态栏。

### 快捷键、鼠标手势、无障碍禁用

- 禁用右键菜单、F3/F5/F7/F11/F12、Ctrl+R/W/T/N/P/S/L/F、Ctrl+Shift+I 等浏览器快捷键。
- 禁用鼠标侧键后退/前进、Ctrl+滚轮缩放、捏合缩放、触控板滑动导航、多指触摸手势、图片/链接拖拽、外部文件拖入。
- 禁用下载、缩放、状态栏、开发者工具、平台无障碍接口接入（`--disable-platform-accessibility-integration`）。
- 保留游戏正常按键（WASD、Esc、Tab、数字键等）及输入框的 `Ctrl+C/V/X/A/Z/Y`。

### 网络与画质优化（默认直连，绕过梯子/系统代理）

国内云游戏走境外 HTTP 代理会绕远路，导致接口耗时从约 0.2s 涨到 1.5–2.4s、WebSocket 延迟 500ms+、云游戏节点测速失败并自动压画质码率（画面变糊）。

因此本客户端：

- **默认直连（`--no-proxy-server --proxy-bypass-list=*`）**，即使系统开着梯子/代理也不走它，保证低延迟和高画质码率。
- 托盘菜单提供 `使用系统代理（梯子）` 开关（默认关闭），若特殊网络环境确需代理可手动开启并重启。
- 连通性探测（NetworkMonitor）同样遵循直连/代理模式，直连下测的是真实直连质量而非梯子速度。
- 启用 QUIC（HTTP/3）、TCP Fast Open、6 个官方 origin preconnect、启动时并行预热 7 个官方域名 DNS。
- 1 GB 磁盘缓存、512 MB 媒体缓存；仅在首屏从未加载成功时才做超时重试，进入页面后绝不自动跳回首页。
- 强制高性能 GPU（`--force_high_performance_gpu`）、GPU 光栅、零拷贝、硬件视频解码；运行期间阻止息屏睡眠。

### 性能优化

- 主进程设为 High 优先级，并通过 Toolhelp32 将本进程树下的全部 `msedgewebview2.exe` 子进程（渲染/GPU/网络/浏览器）提为 High（只改自己的进程树，不动后台其他软件）。
- 单实例运行：重复启动 exe 会把已有全屏窗口拉回前台，不重复开多个客户端。

## 隐私与登录数据

- 所有登录凭据仅存于本机 WebView2 持久化配置目录；日志只记录脱敏后的主机与路径（scheme + host + path），不记录 Cookie、密码或完整查询串。
- 仓库与 Release 均不包含任何用户的登录配置目录（`YunMingChaoData`、`UserData` 等均被 `.gitignore` 排除）。
- 账号服务端会话有效期由库洛服务器决定；若在网页内主动退出登录或服务端会话过期，需要重新登录。

## 从源码构建

环境：Windows 10/11 x64 + .NET Framework 4.x 自带 `csc.exe`（无需安装 Visual Studio）。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\build.ps1
```

构建产物位于 `dist/`：

- `云鸣潮全屏版.exe`：单文件便携客户端（内嵌 WebView2 托管 DLL、x64 加载器和注入脚本）
- `YunMingChaoFullscreen-Setup-1.1.0.exe`：安装器（内嵌上面的客户端与使用说明）
- `YunMingChaoFullscreen-Portable-1.1.0-win-x64.zip`：便携压缩包
- `SHA256SUMS.txt`：SHA-256 校验

## 源码结构

| 文件 | 作用 |
| --- | --- |
| `native/Program.cs` | 入口、单实例互斥、内嵌程序集解析、启动自检与错误兜底 |
| `native/AppHost.cs` | 全屏主窗口、WebView2 生命周期、设置、导航白名单、全屏弹窗子窗口、托盘、性能与网络策略 |
| `native/DataRootResolver.cs` | 可写数据根目录选择与直连/系统代理偏好持久化 |
| `native/NetworkMonitor.cs` | DNS 预热与连通性/黑洞探测 |
| `native/ProcessTuner.cs` | 提升自身 WebView2 子进程优先级 |
| `native/injected.js` | preconnect 提示、快捷键与手势拦截 |
| `native/NativeMethods.cs` | Win32 API P/Invoke |
| `native/app.manifest` | PerMonitorV2 DPI 声明与普通权限（asInvoker）清单 |
| `installer/Installer.cs` | 原生安装器/卸载器（支持图形模式与 `/S` 静默模式） |
| `scripts/build.ps1` | 一键编译客户端与安装器并打包 |

## 已知边界

- Windows 系统级组合键（Win、Alt+Tab、Ctrl+Alt+Del、Ctrl+Shift+Esc）由操作系统接管，客户端不拦截。
- 若安装时碰到其他厂商杀软拦截写开始菜单/注册表，安装器会尽量完成主体安装与快捷方式；如提示拦截，请允许本程序。
