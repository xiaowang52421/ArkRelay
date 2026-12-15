# 独立版验证与开发

[返回使用说明](../README.md)

## 如何看这版的测试结果

以下结果来自 Windows x64。**没有使用登录账号实战**。测试窗口能验证画面识别、按钮定位、停止条件和写盘。游戏进程是否接受消息、不同版本的 UI、代理记录、活动弹窗和网络变化还需在实际环境核对。

| 范围 | 已完成的检查 |
| --- | --- |
| 养成与调度 | 1,289 项检查，涵盖 441 名干员的养成费用、目标达成后的零缺口、共享库存、配方、开放日、七天排期、预算和寻访概率。314 个关卡逐一核验掉落数据和分组。 |
| 桌面 | 在真实 WebView2 操作八个页面，检查建档、练度、目标、库存、试算、寻访、未保存提醒和持久化。桌面内容区使用 1272 × 720 和 846 × 515 两种尺寸。 |
| 识别 | 51 张公开游戏画面按预期分类，包括无法识别和画幅不符的样例。103 个物品分别在两种尺寸和偏移下检验，共 206 次。两张 1-7 与一张 CE-6 单局三星结算核对了物品和数量。这些样例参与过调试，不能用来估计真实准确率。 |
| Windows 输入 | 使用真实窗口捕获、离线 OCR 和窗口消息，在 1600 × 900 测试窗口核对缩放、点击、按住拖动和取消。在 1280 × 720 窗口中运行发行程序的任务进程，按下面的七组场景核对结果。测试关闭鼠标对齐。 |
| Android | 验证前台包名，包括官服、B 服、错误渠道和系统窗口。 |
| 安装与升级 | 在隔离目录核对安装文件、快捷方式、覆盖安装、被占用程序的保护、卸载及 `UserData` 保留。确认 0.1 便携包可直接升级，旧设置、档案和记录保持原样。分别移去本地运行库、模型时，识别进程报告缺失文件。 |

### 七组场景

| 名称 | 执行和断言 |
| --- | --- |
| `daily` | 主界面出发，收取基建产物、访问好友、通过上一次作战进入 1-7，开启代理，打完一局后补齐固源岩，领取日常、检查周常，返回主界面。共 22 次操作，消耗 6 点预算。 |
| `fixed` | 终端打开主题曲，滑动选章，从地图进入 1-7。设最多 4 局，理智预算 12。两局结算分别读到 2 份、1 份基础作战记录，合计 3 份，预算用完即停。 |
| `supplies` | 从资源收集打开 CE-6，目标 9,200 龙门币，读到单局 10,000 后停止。 |
| `scan` | 自首页进入干员与仓库，翻页、识别末端、校验部分干员和物品数量，档案保持原状。 |
| `imports` | 无设备连接时读取五张本地截图，返回待复核清单。再用两张结算截图检查只读预览，均未自动写入档案。 |
| `short` | 1-7 剩余 2 点理智，未发送任何操作。 |
| `stop` | 编队确认后出现连接错误，停止操作，档案维持待核对状态。 |

回放混用公开截图与测试程序绘制的文字和几何控件。关卡详情开关、部分章节与资源菜单、基建待办、周常和异常提示使用测试控件。每一步都运行正式的截图、识字、判断和输入代码。窗口仅在接收到预期位置的操作后切换画面。回放不模拟真实战斗时长。截图来自不同账号，只用于离线测试。

## 从源码构建

需要 Windows x64、.NET 10 SDK、PowerShell 7.2+、WebView2 Runtime、Microsoft Visual C++ x64 运行库和可显示简体中文的 Windows 桌面。首次还原访问 NuGet。首次构建还从 PyPI 下载固定版本的 RapidOCR 包，并校验压缩包和两个模型的 SHA-256。缓存位于 `.local/ppocr-v4`，发布时只带所需的两个模型。编译与运行均不需要 MAA 或 Python。

关闭同名游戏窗口后在仓库根目录执行以下命令。测试使用单独的临时档案和测试窗口，不会连接账号。

```powershell
.\tools\verify.ps1
dotnet run --project .\src\ArkRelay -c Release
```

`verify.ps1` 构建解决方案，依次运行核心、桌面和 Windows 识别检查，并启动应用子进程完成实时预览及本地单张截图检查。`-Screenshots` 可指定桌面检查的截图输出目录。只跑纯规划测试可用 `dotnet run -c Release --project tests/ArkRelay.Checks`。

### 复现可选的截图回放

额外的 `-ReplayFrames` 要求本地准备一套图片。下表为本次使用的公开问题和文件名。链接仅供追溯，没有引入该项目的代码或模板。保存原始图像，保持画幅、分辨率和内容不变。请勿将截图、设备、日志或档案提交到仓库。

| 场景 | 文件与来源 |
| --- | --- |
| 主界面、基建、退出确认 | [home.png](https://github.com/MaaAssistantArknights/MaaAssistantArknights/issues/19206)、[base.png](https://github.com/MaaAssistantArknights/MaaAssistantArknights/issues/11758)、[leave.png](https://github.com/MaaAssistantArknights/MaaAssistantArknights/issues/11463) |
| 好友列表、访问上限 | [friends.png](https://github.com/MaaAssistantArknights/MaaAssistantArknights/issues/19494)、[limit.png](https://github.com/MaaAssistantArknights/MaaAssistantArknights/issues/14357) |
| 上一关为 1-7、其他终端、第三章、货物运送地图 | [terminal.png](https://github.com/MaaAssistantArknights/MaaAssistantArknights/issues/15956)、[other.png](https://github.com/MaaAssistantArknights/MaaAssistantArknights/issues/19183)、[chapter.png](https://github.com/MaaAssistantArknights/MaaAssistantArknights/issues/2226)、[ce-map.png](https://github.com/MaaAssistantArknights/MaaAssistantArknights/issues/3565) |
| 编队、两张 1-7 结算、CE-6 结算 | [team.png](https://github.com/MaaAssistantArknights/MaaAssistantArknights/issues/4022)、[result.png 与 result2.png](https://github.com/MaaAssistantArknights/MaaAssistantArknights/issues/3049)、[ce-result.png](https://github.com/MaaAssistantArknights/MaaAssistantArknights/issues/2747) |
| 任务、获得物资 | [tasks.png](https://github.com/MaaAssistantArknights/MaaAssistantArknights/issues/14838)、[received.png](https://github.com/MaaAssistantArknights/MaaAssistantArknights/issues/14403) |
| 干员列表 | [roster.png](https://github.com/MaaAssistantArknights/MaaAssistantArknights/issues/18816)、[roster2.png](https://github.com/MaaAssistantArknights/MaaAssistantArknights/issues/16453) |
| 仓库全部、养成材料 | [depot.png](https://github.com/MaaAssistantArknights/MaaAssistantArknights/issues/18041)、[stock.png](https://github.com/MaaAssistantArknights/MaaAssistantArknights/issues/10705)、[stock2.png](https://github.com/MaaAssistantArknights/MaaAssistantArknights/issues/17292) |

```powershell
$dir = 'D:\ArkRelayTest'
.\tools\verify.ps1 -ReplayFrames "$dir\frames" -Screenshots "$dir\shots"
```

也可以用自己的截图单独检查。`--corpus` 检查页面分类，`--battle` 读取关卡详情、编队或结算，`--scan` 读取干员和物品。命令在本地输出识别结果，分享前请检查隐私。

```powershell
$checks = '.\tests\ArkRelay.WindowsChecks'
dotnet run -c Release --project $checks -- --corpus "Home=$dir\frames\home.png" "Depot=$dir\frames\depot.png"
dotnet run -c Release --project $checks -- --battle "$dir\frames\result.png" "$dir\frames\ce-result.png"
dotnet run -c Release --project $checks -- --scan "$dir\frames\roster.png" "$dir\frames\stock.png"
```

可选的安卓检查只接受本机回环测试地址。使用空白模拟器，设置为 1280 × 720 横屏并停留在系统桌面。该检查先验证正式入口拒绝非游戏前台，再用设备截图接口读取一次，确认系统画面没有被识别为游戏入口。不会派发触控。

```powershell
dotnet run -c Release --project .\tests\ArkRelay.WindowsChecks -- --android-launcher 'D:\platform-tools\adb.exe' '127.0.0.1:16384'
```

## 打包和验收

使用 [NSIS 3.13](https://nsis.sourceforge.io/Download) 构建中文安装程序。省略 `-MakeNsis` 则只生成 ZIP。输出目录需为新目录。脚本校验模型摘要、运行库、许可文件和打包清单，同时生成 `SHA256SUMS.txt`。使用 `-PackageExe` 可让测试直接调起发布程序的工作进程。

```powershell
$out = 'D:\ArkRelayTest\publish'
.\tools\package.ps1 -OutputDirectory $out -MakeNsis 'D:\nsis-3.13\makensis.exe'
.\tools\verify.ps1 -PackageExe "$out\ArkRelay\ArkRelay.exe"
Get-FileHash -Algorithm SHA256 -Path "$out\*.zip","$out\*-setup.exe"
```

## 规划和识别约定

- 使用[国服快照](../data/README.md)。开发者可用 Python 3.11+ 运行 `python tools/catalog.py --refresh` 更新材料、费用和关卡数据，缓存位于 `.local/cn`。检查 `data/sources.json` 和数据差异后重新验证。物品集合变化时需同步数值索引。
- 多个目标按配方依赖共享库存。合成成本考虑现有原料、加工费和单件理智，不估算副产品。部分经验、零散升级扣费和按材料相加的总理智均为估计。
- 先用全部关卡估计成本，再在允许范围、开放日和剩余预算内逐局选择。均值不足 0.03 件的掉落不单独驱动作战。候选关卡的单位成本最多为全局最低估计的 1.6 倍。经验只主动推荐 LS 关。每种收益按实际缺口截断后相加，不保证整条路线全局最优。
- 识别在本地子进程执行。先核对两帧入口，操作前复查画面。基建仅处理可辨识的收取、交付与信赖，访问好友最多 10 位。活动签到仅处理明确入口及可识别奖励。遇到未知确认、网络问题或超时会停止。
- 确认编队前将库存标记为待核对。只有关卡、代理、倍率、理智、三星和两次结算识别都符合要求，才记录这一局。基建、任务、签到和手动消费不会自动计入材料账。遇到不认识的活动物品、家具或数量不符时，手动核对后再继续。
- 寻访按逐抽动态规划计算，曲线展示前 300 抽，预算最多测算 600 抽。参考[寻访规则](https://prts.wiki/w/寻访规则)及对应卡池公告。

### 首次使用自己的账号

先点「识别画面」，确认渠道与账号。单独扫描仓库并抽查常用材料。基建、访问、领奖可分开运行。首次作战建议选择可靠的 1-7 代理，倍率 ×1，设上限 1 局、预算 6 理智。在关卡详情页再次点「识别画面」，核对计划和消耗，再开始托管。

如要反馈问题，请提供舟策版本、游戏渠道、分辨率、任务名称和停止提示。遮挡昵称、UID、设备序列号、用户名、文件路径和任何登录信息。
