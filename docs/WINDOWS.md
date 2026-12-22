# Queen Bee · Windows x64 开发交接

## 接手位置

当前基线为 0.4.0。先阅读[项目规划书](../NavaX_Device_Automation_Codex.md)、[原始 Kit 说明](../NavaX_Device_Automation_Codex_Kit/README.md)、[开发进度](PROGRESS.md)、[验收矩阵](ACCEPTANCE.csv)和[兼容性表](COMPATIBILITY.csv)。原始 Kit 已按目录展开并与附件逐文件核对。开发使用根目录的 QueenBee.slnx、src、tests、contracts、samples 和 storage。保留 .nxscript 扩展名、nx 命令和样例脚本 ID。

本机上轮记录为 macOS arm64，66 个 .NET 测试和 3 个 USB 辅助单元测试通过，真实 USB 在线 0 台。[Windows x64 原生 CI](evidence/windows-ci.md) 已通过 66 项 .NET 测试、打包、桌面启动及退出检查。可登录 GitHub 下载 [Windows 原生开发包](https://github.com/jmsssss/queen-bee/actions/runs/51056766678/artifacts/17546351689)。请将外层压缩包和内部便携版 ZIP 分别解压。实机测试时 Mac 和 Windows 需分发同一个 .nxscript 文件，分别从目录打包会产生不同的整包摘要。未做 Apple 发行签名，仓库不含证书、信任私钥、配对数据或已签名 WDA。

## 从空目录开始

在 Windows x64 安装 Git、PowerShell 7、[.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) x64 和 [Node.js](https://nodejs.org/) x64。global.json 锁定 SDK 10.0.404，Node 版本为 24.24.0，npm 10 或以上。使用普通用户和较短的可写路径，并预留数 GB 空间。编译和离线测试无需 Mac 或手机。

```powershell
git clone https://github.com/jmsssss/queen-bee.git
Set-Location queen-bee
git rev-parse HEAD
dotnet --version
node -p "process.version + ' ' + process.arch"
npm.cmd --version
dotnet restore --locked-mode
dotnet build -c Release --no-restore
dotnet test -c Release --no-build
node --test tests/usb.test.mjs
node tests/pageflow.test.cjs
```

## 生成可运行的 Windows 目录

在仓库根目录执行。build.ps1 会再次运行还原、编译和单元测试，随后发布四个自包含程序并还原配套运行时。首次构建需要联网访问 NuGet 和 npm。检测到 Inno Setup 6 时也会尝试生成安装器。

```powershell
pwsh -NoProfile -File .\build.ps1
if ($LASTEXITCODE -ne 0) { throw "Build failed" }
node tests/portable.test.mjs
$bin = (Resolve-Path '.\artifacts\0.4.0\win-x64').Path
& "$bin\nx.exe" script replay samples/PageFlow --dev --scenario samples/Replays/advance.json
& "$bin\QueenBee.Desktop.exe" --lab --examples
```

脚本回放成功时输出 OFFLINE_REPLAY，deviceActions 为 0。桌面窗口可在无手机时启动并导入样例。--lab 使用单独的开发数据目录并允许未签名开发包，仅用于自有测试环境。默认运行使用 Observe 模式。发布包生成在 artifacts/0.4.0/QueenBee-win-x64-dev.zip，需保留整个目录结构。首次克隆不含 artifacts、node_modules 或 .tools。

如需从源代码调试 Agent，可先执行 `npm.cmd ci --prefix tools/ios --no-audit --no-fund`，再按[主说明](../README.md)配置 QB_WORKER。可选的原始 Python 契约检查需要 Python 3.10 以上和 jsonschema 4.x。使用 `py -3 tests/verify.py` 运行。

## 下一步验收

1. 先在 Windows 本机验证构建、双脚本动态加载、中文路径、启动退出、卸载和 DPI。按[真机手册](HARDWARE.md)准备有授权的 iOS 18+ 测试机、已签名的 Fixture、预装 WDA、Apple USB 服务和配对环境。
2. 按手册第 2 节在启动服务前设置实际 QB_WDA_ID，确保旧桌面和 Agent 已正常退出。Mac 关机后，先检查 Windows 的 nx.exe doctor --json 和 nx.exe devices --json。无手机时 NO_USB 和退出码 3 表示环境未就绪。不要以管理员身份启动桌面或 Agent。
3. 按顺序验证冷启动只读会话、USB 重插、手机重启解锁、隧道重建和 Windows 重启。单独记录人工干预、失败原因与恢复耗时。随后在 Mac 和多台实机上验证配置隔离、排队与单独停止。
4. 更新 PROGRESS.md、ACCEPTANCE.csv 和 COMPATIBILITY.csv。公开仓库的日志与截图需先脱敏，避开 UDID、签名材料、私密参数和用户目录。缺少硬件的项目继续标记未验证。

## 给下一轮开发会话

可直接使用以下提示。

> 请在 Windows x64 上继续开发 Queen Bee。先读根目录 README.md、docs/WINDOWS.md、NavaX_Device_Automation_Codex.md 和 docs/PROGRESS.md，核对 Git 状态和最新验收矩阵。优先复现 Windows 原生编译、测试、打包，再按 docs/HARDWARE.md 验证 P0/P1。真实设备和模拟测试分开记录。不要改写原始 Kit，不要提交证书、真实设备数据或构建缓存。完成后更新进度、验收矩阵和兼容性记录。
