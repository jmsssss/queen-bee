# P0 / P1 真机验收手册

此处是待执行步骤。仅使用获准测试手机与 Fixture。不要在真实账户上运行。每个环境记录本机 UTC 时间、机型、iOS、Hub、脱敏 ID、签名到期日、操作员人工干预、断开和恢复耗时以及 nx JSON 输出。不要保存原始 UDID、私钥、屏幕内容或完整 Appium 日志。

## 1. 一次性准备签名与测试应用

1. 在受控 Mac 上按根目录 README 安装锁定 npm 依赖。打开 samples/Fixture/QueenBeeFixture.xcodeproj，确认 io.navax.fixture 可由选定开发团队签发。项目使用 iPhoneOS SDK，提供 page、nextPage、末页禁用、4 秒延迟、遮挡弹窗和 testTag。若团队无权使用此 ID，需先协调可用标识并同步修改 Fixture、两个脚本目标和 Domain 测试策略，再重新验收。
2. 准备匹配目标手机的开发描述文件、可签名身份和独立 WDA Runner ID。QB_WDA_ID 不含 .xctrunner。脚本只在临时副本中修改 Runner ID，使用本机签名，排除 Runner 顶级 Frameworks/XC* 后重新签名并校验。它不注册设备、不上传凭据，也不会自动安装。本轮只做过 bash 语法检查，未签名或验证安装。
3. 依据 [预装 WDA 官方指南](https://appium.github.io/appium-xcuitest-driver/latest/guides/run-preinstalled-wda/)，普通 xcodebuild 安装成功仍不足以证明可独立启动。请核对嵌入框架和实际 bundle ID。未签名 ZIP 仅供检查构建，不能直接装机。

```bash
source tools/env.sh
export QB_TEAM='替换为团队ID'
export QB_WDA_ID='替换为已配置的Runner基础ID'
export QB_SIGNER='替换为匹配的Apple开发身份指纹'
tools/ios/prepare-signed.sh
# 使用上一步打印的本地目录和本地 Xcode 设备标识，以下操作仅限验收手机
xcrun devicectl device install app --device "$LOCAL_DEVICE" "$SIGNED_DIR/QueenBeeFixture.app"
xcrun devicectl device install app --device "$LOCAL_DEVICE" "$SIGNED_DIR/WebDriverAgentRunner-Runner.app"
```

首次解锁、信任开发者、开启开发者模式和开发者磁盘映像准备按 Apple 提示完成。若签名、磁盘映像、Xcode 或 iOS 版本不匹配，保留故障，勿关闭系统安全设置。签名有效期、设备注册配额和平台许可单独管理。

## 2. Windows 11 x64 独立冷启动

[非 Mac 主机限制](https://appium.github.io/appium-xcuitest-driver/latest/guides/non-macos-hosts/) 要求 iOS 18+ 真机，显式指定 UDID 和系统版本。本实现通过本机 USB 获取，固定访问 127.0.0.1:4723，默认 usePreinstalledWDA=true。没有 Mac 代理，不使用 usePrebuiltWDA。Windows 禁止 QB_WDA_BUILD=1。本轮不提供外部 WDA URL 接管路径。

- 签名准备完成后关闭 Mac。Windows 冷启动，检查 Apple Mobile Device Service 和驱动，使用数据线连接指定手机并解锁。为证明 USB 路径，验收期间关闭手机无线网络连接并断开其他代理。保留 Mac 电源状态的人工见证，程序无法独立证明另一台机器关机。
- 在 0.4.0 解压目录使用随包运行时。启动 Agent **之前** 设置下列环境变量，替换为与实际签名一致的基础 ID。同一用户运行普通 Agent 与独立的管理员隧道终端。Appium 启动后重测。

```powershell
$env:QB_WDA_ID = '已配置的Runner基础ID'
$env:QB_HOME = Join-Path $env:LOCALAPPDATA 'QueenBee-Dev'
Remove-Item Env:QB_IOS, Env:QB_WORKER -ErrorAction SilentlyContinue
Start-Process -FilePath .\QueenBee.Agent.exe -ArgumentList '--appium','--dev','--fixture'
.\nx.exe doctor --json
.\nx.exe devices --json
```

另一个管理员 PowerShell 在同一解压目录运行以下命令，替换为 devices 中的 16 位摘要。此窗口保持打开，结束后 Ctrl+C。多设备时同一命令追加多个 ID。工具仅接受当前 USB 枚举到的设备，调用锁定版 [RemoteXPC 隧道](https://appium.github.io/appium-xcuitest-driver/latest/guides/remotexpc-tunnels-real-devices/) 工具，断连重试最多 5 次。第三方隧道控制台可能含原始标识，不要直接上报。

```powershell
.\tools\ios\node.exe tools/ios/usb.mjs --tunnel DEVICE_ID
```

回到普通终端。若服务与管理员属于不同用户、隧道已存在但本机注册表端口为空或不为 42314，可显式运行 `.\tools\ios\node.exe tools/ios/usb.mjs --link-registry DEVICE_ID`。它只在本机端口 42314 的隧道与指定 USB 记录相符后写入当前用户的 Appium 注册端口。仅在专用验收环境执行，避免覆盖其他测试工具的注册。下列 session 会真实创建会话、读取页码、删除会话。手动将 Fixture 重置到第 1 页后再执行 pageflow。检查 CONFIRMED 和页码确实递增一次。失败则保留 exit code 与原因，禁止用离线测试代替。

```powershell
.\nx.exe doctor --json
.\nx.exe session --device DEVICE_ID
.\tools\ios\node.exe tools/verify.mjs pageflow DEVICE_ID
.\nx.exe report
.\nx.exe recover --device DEVICE_ID --case usb --seconds 240
.\nx.exe recover --device DEVICE_ID --case reboot --seconds 240
.\nx.exe recover --device DEVICE_ID --case tunnel --seconds 240
```

三条 recover 命令逐轮执行。每轮先等待 JSON 流出现 LIVE_SESSION，此时只读会话仍打开，设备已独占。进度码为 100，以最后一行和进程退出码判定结果。

- usb 拔掉指定数据线，出现 OFFLINE 后重新插入并解锁。
- reboot 手动重启同一手机，等待 OFFLINE 后解锁并记录人工步骤。程序只能证明设备离线及恢复，实际重启需人工见证。
- tunnel 只停止隧道，保留 USB 连接。出现 TUNNEL_LOST 后重新执行管理员隧道命令。

要求同一设备、新的隧道记录、递增的租约代次、不同的 session 摘要、再次读取页码以及新会话关闭。检查 NEW_SESSION、oldClosed、closed 和 recoveryMs。旧连接中断时可能无法确认清理，此时 oldClosed 为 false，另行核对服务残留。没有观察到断开、设备变化或超时均不能算恢复成功。未重建隧道时记录手工干预。不会自动恢复写任务。Windows 重启、证书过期和系统升级另行测试。

## 3. macOS 独立验收

同一部手机改接 Mac。断开 Windows。先在启动 Agent 的终端设置 QB_WDA_ID，按 README 的终端 A、B 操作。在 B 获得设备 ID 后，在第三个终端使用相同项目目录和已审核的本地 Node 安装运行独立隧道。核对普通用户与隧道进程的 Appium strongbox 注册端口相同。若启动后仍为 START_REMOTEXPC，排查注册端口、配对、开发模式和线缆。勿将 Appium 或 Agent 提权。

```bash
source tools/env.sh
sudo "$(command -v node)" tools/ios/usb.mjs --tunnel DEVICE_ID
# 若普通账号读取不到已存在的 42314 注册端口，另在普通终端运行
node tools/ios/usb.mjs --link-registry DEVICE_ID
```

回到 B 执行以下命令。若没有全局 Node，先把工作区 .tools/node_modules/.bin 加入 PATH。可在另一轮设置 QB_WDA_BUILD=1 后重新启动 Agent 以测试 Mac 专用 Xcode 构建路径，需本机 Xcode 已配置对应签名。两种启动方式分别记录。

```bash
nx doctor --json
nx session --device DEVICE_ID
node tools/verify.mjs pageflow DEVICE_ID
nx recover --device DEVICE_ID --case usb --seconds 240
nx recover --device DEVICE_ID --case reboot --seconds 240
nx recover --device DEVICE_ID --case tunnel --seconds 240
```

## 4. 多机、超时和核对

在三台测试机上准备同一 Fixture。第一、第二台都手动切到第 2 页，第三台仅读取设备信息。此检查会真实写第一台一次，第二台应保持原页，第三台不启动 UI 会话。

```bash
node tools/verify.mjs isolation ID1 ID2 ID3
nx report
```

逐台核对设备、版本和 runId。另一次在首机开启延迟后启动 PageFlow，单独 nx stop --run RUN_ID，其他两台应继续。若点击已发出但断言没有完成，预期 UNKNOWN 和 AWAITING_REVIEW。保持隔离，人工核实 Fixture 的原始页码与操作证据。仅在 --fixture 模式下由当前本机受信操作者登记已核对结果。示例命令 nx review --run RUN_ID --outcome CONFIRMED --evidence REVIEW_ID，其中 REVIEW_ID 为 6 至 64 位非敏感核对引用。只有可靠否定证据才能改用 REJECTED。无证据时保持隔离。此流程不提供业务核对或账户授权。

其他验证包括末页禁用、遮挡弹窗、暂停恢复、单机断线时其他实例继续、紧急停止后重启仍拒绝新运行。nx halt 返回本机受理以及待排空数量，nx reset 仅在没有活动实例时解除。未测试混合终端和 100 台负载。

## 5. 单机等待队列与互不干扰

使用两个已获授权的测试设备，确认启动 0.4.0 的 Agent 和桌面，分别在两个终端记录 nx report --device DEVICE_ID。在第一台打开 Fixture 的延迟设置，发起 PageFlow 后立即把 DeviceInfo 加入其队列。在第二台独立运行 DeviceInfo。若第一项已结束，收到 RUNNING 时本次没有实测到排队，需另行复测。只使用返回 QUEUED 的样本验收等待。

1. 观察 nx queue --device DEVICE_ID。正常完成时，核对等待项沿用原 runId、获得新 epoch、只启动一次。
2. 另起一轮，使用 nx dequeue --run QUEUED_RUN_ID 撤销单项。验证当前运行和第二台不受影响。下一轮设置 --wait-seconds 1，等待过期并验证未获租约。
3. 重复测试停机、USB 断开和应用异常，核实首台等待项均取消，第二台可继续。若出现 UNKNOWN，先按第 4 节人工核对。不要为重试而清除未知状态。
4. 执行本机急停，核对所有设备、待排空数量、取消数量和任务终态，重启后确认未补跑。分别记录实际干预和恢复耗时。

## 6. 分组和批量挂载验收

两台测试设备均手动停在 Fixture 第 2 页。确定当前使用 --fixture 开发环境，已完成身份和会话检查。

1. 在 PageFlow 下保存 maxPages 为 2 的模板，将两部手机存为一个本地组。只给第一部写入 4 的单机覆盖。取消“本次用表单覆盖”。
2. 预览应显示首台采用单机值 4，第二台采用模板值 2。先不提交，断开第二台。对旧预览确认应失败，不得产生新挂载。重新预览应列出离线原因，默认策略不能提交。选择仅就绪策略时应只允许第一台。用“仅保存挂载”核实不会点击。
3. 接回第二台并重新验收会话，按两台均在线的状态重新预览、保存。修改模板后，以原绑定 ID 分别运行。检查第一台仅翻一页，第二台保持第 2 页，并检查动作及回执。停机和断线核对按前文执行。
4. 在 Windows 和 Mac 分别复测，记录脚本摘要、设备别名、模板来源、异常原因和操作耗时。不得把离线单元测试当作本节结果。
