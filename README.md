# Codex-TokenLens

**简体中文**　·　[English](README.en.md)　·　[MITNC-1.1 · MIT + No Capture](LICENSE)

**哪个项目用得最多，哪个对话还在跑，按现在的速度能用到几点？**

TokenLens 是 Windows 上的 Codex 用量浮窗。点开项目能看到每个对话的消耗，还能估算周额度用到几点，设置重置倒计时。

**[下载中文版 · Windows x64](https://github.com/Fxhbm/Codex-TokenLens/releases/download/v1.1.2/Codex-TokenLens-v1.1.2-zh-CN-win-x64.zip)**　·　[Download in English](https://github.com/Fxhbm/Codex-TokenLens/releases/download/v1.1.2/Codex-TokenLens-v1.1.2-en-US-win-x64.zip)　·　[全部版本](https://github.com/Fxhbm/Codex-TokenLens/releases)

<p align="center">
  <a href="docs/dashboard.png"><img src="docs/dashboard.png" width="35%" alt="大号 Tibo 倒计时、周额度、用量走势和耗尽预测"></a>
  &nbsp;
  <a href="docs/quota.png"><img src="docs/quota.png" width="61%" alt="用券菜单，比较现在、预计耗尽时和自定义时间的收益，设置本地倒计时"></a>
</p>

> 独立开发的工具，与 OpenAI 无隶属关系。截图和动图均由程序使用虚构数据生成。

## 开始使用

1. 在 Windows x64 上登录 Codex，运行一次任务，确保本机已有会话记录。
2. 从 [Releases](https://github.com/Fxhbm/Codex-TokenLens/releases/latest) 选择 `zh-CN` 中文版或 `en-US` 英文版。解压后运行 `TokenLens.exe`。升级时先退出旧版，保留本机数据目录即可沿用原有设置。
3. 如果缺少运行环境，请安装微软的 [.NET 8 Desktop Runtime · Windows x64](https://dotnet.microsoft.com/en-us/download/dotnet/8.0)。已安装 .NET 8 桌面运行时的电脑可以直接运行。

两个版本共用设置和缓存，一次只运行一个。请先退出浮窗再切换语言。发行包尚未做代码签名，可用对应版本的 `SHA256SUMS.txt` 核对下载文件。

首次启动会扫描本机历史，此后每 3 秒增量刷新。历史记录较多时，完整统计需要一点时间。拖动标题栏可移动浮窗，双击可切换精简模式，图钉竖直实心时已置顶，倾斜空心时已取消置顶。界面跟随 Windows 的动画效果设置。

**看懂浮窗**　圆环代表账号周额度剩余比例。旁边带有 ≈ 的 Token 数是估算值。下方 30 根柱覆盖近 1 小时，每根代表 2 分钟，薄荷色部分对应最近 10 分钟。鼠标划过柱子即可看到时间和用量。「统计说明」列出账号核对时间、估算依据和缓存用量。

## 项目与对话

点击「全部项目」，再点击任一项目展开对话。切换「今天」和「近 1 小时」可以分清全天用量最高的项目和眼下仍在消耗的任务。

[![展开对话、切换到近一小时并收起明细的界面演示](docs/projects.gif)](docs/projects.png)

[打开高清静态图](docs/projects.png)

- **占比**　项目以本机同期总量为分母，对话以所属项目的同期用量为分母。项目行已包含各对话，合计不会重复相加。
- **今天**从本机零点起算。中途发生周额度重置，之前的消耗仍会保留。「本周期」从当前周额度的起点算起。选中统计范围后也可用方向键左右切换。
- **预测依据**可选最近 10 分钟或 1 小时。右侧各列是再运行相应时长预计新增的 Token，可填写 1–1440 分钟。暂停的任务可能显示零。预测没有按剩余额度截断。
- **归属**优先匹配本机 Codex 项目目录。未绑定项目时按工作目录分组。主对话以 ID 区分，多层子代理和能追溯到父会话的后台任务归入发起它们的主对话。

## 周额度、重置券和提醒

点击浮窗的「周额度剩余」或重置券所在区域，查看可用券总数、最早到期的券、下一次周重置时间和试算结果。

拖动两个滑块，改变已过天数和假设已用比例，「自定义试算」行会同步更新。

- **Tibo 预计重置**是可选的一次性时间。按本机时间选择日期，填写 24 小时制的时分，点「保存时间」。主窗顶部和精简模式都会显示大号倒计时。点它即可修改或清除。
- 只查询额度和可用券，**没有兑换按钮，不会自动用券**。具体能否兑换、券的覆盖范围和新排期以账号页面为准。可查阅 [OpenAI 重置规则](https://help.openai.com/en/articles/20001498-how-resets-work-in-codex)。

## 三种桌面提醒

| 预计时间已到 | 额度已恢复 | 额度已用尽 |
| :---: | :---: | :---: |
| [![琥珀色到点提醒](docs/due.png)](docs/due.png) | [![绿色重置提醒](docs/restored.png)](docs/restored.png) | [![红色耗尽提醒](docs/empty.png)](docs/empty.png) |
| 倒计时归零，继续等待账号确认。 | 检测到真实重置，收起倒计时。 | 检测到周额度剩余 0%，继续监测恢复。 |

若额度提前恢复，会跳过原定的到点提醒。若恢复较晚，倒计时转为超时计时，确认恢复后再提醒。提醒窗口置顶，提示音受系统音量和声音设置影响。监测需要电脑处于唤醒状态且程序在运行。

以上三种窗口均在隔离环境中用模拟事件触发并截图。已检查关闭、提前重置、延迟恢复以及重启后避免重复提醒。实际提醒时间取决于额度数据更新和本机轮询。

### 用券时机怎么算

如果一张券能把本周额度补到 100%，已经用了多少，就能补回多少。若兑换后立即启用新的七天周期，原排期被替代，可以用下面这个指标比较不同的用券时机。

**折算收益（百分点） = 已用额度（百分点） − 本周期已过小时数 ÷ 168 × 100**

| 周期已过 | 已用额度 | 当下能补回 | 按周均速度折算 |
| ---: | ---: | ---: | ---: |
| 1 天 | 100% | 100 个百分点 | +85.7 个百分点 |
| 2 天 | 100% | 100 个百分点 | +71.4 个百分点 |
| 3 天 | 100% | 100 个百分点 | +57.1 个百分点 |
| 5 天 | 100% | 100 个百分点 | +28.6 个百分点 |
| 6 天 | 100% | 100 个百分点 | +14.3 个百分点 |
| 6 天 | 50% | 50 个百分点 | −35.7 个百分点 |

折算值只比较时间成本。最后一行仍能补回 50 个百分点，负数不会从账号扣除。对同样的已用比例，越早用券，折算值越高。如果已经用完、手上还有任务，及时恢复更有价值。若即将正常重置且任务可以暂停，等待也可能更合适。无需为提高折算值刻意制造消耗。

## 统计口径与隐私

- 本地用量来自 `CODEX_HOME` 或用户目录下的 `.codex`。程序扫描 `sessions` 和 `archived_sessions`，提取新增 Token，过滤重复上报与首条继承的累计值。输入含缓存，推理和缓存字段不额外累加。已删除或未同步到本机的历史无法计入。
- 读取项目映射和会话名称时，会查询本机 `state_5.sqlite` 的只读快照、`session_index.jsonl` 和会话头。Codex 本地格式变化可能导致部分记录无法归类。
- 读取压缩历史 `.jsonl.zst` 需要默认路径 `C:\Program Files\Git\mingw64\bin\libzstd.dll`。可安装 [Git for Windows](https://gitforwindows.org/)。本项目未捆绑该库，缺少时普通日志仍可用。
- 账号周额度通过已安装的 Codex 客户端进程调用 [只读额度接口](https://developers.openai.com/codex/app-server/)。支持 Microsoft Store 桌面版和默认目录下的 npm x64 客户端。平时约 30 秒查询一次，临近目标或即将耗尽时约 10 秒一次。无法连接时继续读取本机日志。当前版本只跟踪 7 天窗口，其他限额请看官方用量页。
- 账号额度可以跨设备和产品共享。**剩余 Token 与预计耗尽时间均为估算**。近一小时观测到至少 3 个百分点的变化时优先采用该时段的 Token 与额度变化比例，否则回退到本周期样本。样本不足时暂不显示估值。模型、缓存和任务类型变化都会影响结果。[官方用量说明](https://help.openai.com/en/articles/11369540-using-codex-with-your-chatgpt-plan)
- 本工具不上传会话、项目名或本地统计，不读取登录密钥，不发起模型任务。Codex 客户端自行处理官方账号请求。统计缓存、最近的额度信息和预计时间保存在 `%LOCALAPPDATA%\Codex-TokenLens`。截图分享前请检查项目和对话标题。
- 卸载时先退出程序，移除解压目录即可。如需清除本机缓存，还可移除上述应用数据目录。请保留原始 Codex 数据。

## 从源码构建

在 Windows x64 安装 [.NET 8 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/8.0)，在仓库根目录用 PowerShell 运行以下命令。

```powershell
dotnet run --project .\tests\Tests.csproj -c Release
dotnet publish .\TokenLens\TokenLens.csproj -c Release -o .\publish\zh
dotnet publish .\TokenLens\TokenLens.csproj -c Release -p:TokenLensLanguage=en -o .\publish\en
```

测试使用合成数据。启动时可用 `--en` 或 `--zh` 指定界面语言。启动时添加 `--projects` 可直接打开项目排行，`--quota` 可直接打开用券试算。无需配置 API Key。

## 许可证

[MITNC-1.1 · MIT + No Capture](LICENSE) · © 2026 Fxhbm

本项目采用官方 MITNC-1.1（MIT + No Capture）源代码可用许可证，而非 OSI 认可的开源许可证。合规使用者可按许可证使用、修改、分发和销售本项目；第 2 条根据 AI 厂商的行为界定排除对象，并对文本与数据挖掘等用途保留权利。独立用户使用第三方 AI 服务须遵守第 2(d) 条的限定条件。详见[完整许可证](LICENSE)。
