# 验证范围与开发说明

[返回使用说明](../README.md)

## 首版验证范围

| 项目 | 本地检验内容 | 尚需玩家环境验证 |
| --- | --- | --- |
| 规划 | 441 名干员的满练度费用和达标后零费用，精英化、技能、专精、模组、经验、库存共用、合成、跨日排期、预算与按掉落换关。含寻访概率边界和非法输入，共 964 项检查。 | 上游数据更新、活动特殊收益和个人额外奖励。 |
| 窗口 | 实际加载 WebView2，操作八个页面，覆盖建档、目标、仓库、试算、寻访、离页提醒及写盘。检查 1272 × 720 和 846 × 515 两种界面尺寸。 | 其他桌面缩放、输入法与多显示器。 |
| 引擎 | 导入官方 ZIP 并校验，拒绝错误文件。使用真实 MaaCore 加载资源，接受 314 个作战和 7 个非作战配置。拒绝空白图、竖图和比例异常图。 | 接受参数不能证明所有关卡都能导航并打完。 |
| PC 窗口回放 | 在自建窗口中显示一张[公开问题中的国服主页截图](https://github.com/MaaAssistantArknights/MaaAssistantArknights/issues/19206)，捕获 1280 × 720 画面并定位 7 处标志。连续通过两次主页核验。分别启动基建、访问、领奖、终端、干员、仓库入口，在首次按下时中止，核对位置。 | 不包含真实游戏进程、页面跳转、领奖结果或实战。回放图片及测试日志不随仓库和发行包提供。 |
| Android | 隔离的 Android-x86 9 测试系统经 ADB 连接。首次开机时出现截图超时、系统窗口服务重启。恢复后，应用层拒绝了非游戏前台，独立调用 MaaCore 成功获取 1280 × 720 系统提示画面，判定不可执行。另有官服与 B 服包名测试。 | 在个人模拟器和 USB 手机实测完整流程。 |
| 分发 | 在隔离目录安装、覆盖安装、卸载、校验便携文件，保留用户数据。独立程序使用回放窗口执行只读预览。 | 不同 Windows 版本、运行库缺失与企业策略。 |

## 本地构建

使用 Windows x64、.NET 10 SDK、PowerShell 7.2+ 与 WebView2 Runtime。首次还原需要访问 NuGet。运行界面和回放检查需要交互式 Windows 桌面。无需登录游戏。

```powershell
.\tools\verify.ps1
dotnet run --project .\src\ArkRelay -c Release
```

验证脚本会先构建整个解决方案，随后执行 `ArkRelay.Checks` 和 `ArkRelay.DesktopChecks`。桌面检查使用临时档案，退出后移除。单独运行跨平台核心检查可用 `dotnet run -c Release --project tests/ArkRelay.Checks`。

### 选择性验证原生引擎

将 [MAA Windows x64 原版压缩包](https://github.com/MaaAssistantArknights/MaaAssistantArknights/releases/tag/v6.23.4) 保存在测试目录，下面的 `--install` 命令要求目标引擎目录尚不存在。需要自行提供一张没有弹窗的国服默认主题主页原图。只测试引擎加载时可以省去 `-HomeImage` 和 `-PackageExe`。

```powershell
$dir = 'D:\ArkRelayTest'
$engine = "$dir\MAA-v6.23.4"
dotnet run -c Release --project tests/ArkRelay.WindowsChecks -- --install "$engine-win-x64.zip" "$engine"
.\tools\verify.ps1 -Engine $engine -HomeImage "$dir\home.png" -Screenshots "$dir\shots"
```

回放程序使用自己创建的测试窗口。带 `-PackageExe` 的只读预览还要求没有同名游戏窗口，原生库放在专用测试目录下的 `MAA-v6.23.4`。日志只保存在测试机。不要将个人截图、日志或档案加入 Git。

独立的安卓检查要求**空白测试模拟器**，前台停留在安卓桌面或系统界面。它先验证应用层拒绝非游戏前台，随后单独调用原生接口截图，检查画面不会被识别成可执行主页。它不会派发游戏任务。地址限本机回环，端口按实际修改。

```powershell
dotnet run -c Release --project tests/ArkRelay.WindowsChecks -- $engine --android-launcher 'D:\platform-tools\adb.exe' '127.0.0.1:16384'
```

### 生成安装版和便携版

使用 [NSIS 3.13](https://nsis.sourceforge.io/Download) 构建中文安装程序。省略 `-MakeNsis` 则仅构建 ZIP。输出目录必须是新目录，脚本会复用版本号，附加第三方许可并生成 `SHA256SUMS.txt`。

```powershell
$out = 'D:\ArkRelayTest\publish'
.\tools\package.ps1 -OutputDirectory $out -MakeNsis 'D:\nsis-3.13\makensis.exe'
.\tools\verify.ps1 -Engine $engine -HomeImage "$dir\home.png" -PackageExe "$out\ArkRelay\ArkRelay.exe"
Get-FileHash -Algorithm SHA256 -Path "$out\*.zip","$out\*-setup.exe"
```

## 数据与决策过程

- 运行时读取仓库中的[国服快照](../data/README.md)。使用 Python 3.11+ 运行 `python tools/catalog.py --refresh` 可下载最新输入并重建快照，缓存位于 `.local/cn`。上游会变化，提交更新前请检查 `data/sources.json`、数据差异和规划用例。
- `ArkRelay.Core` 汇总所有培养目标及额外备料，按配方依赖顺序扣除库存。比较合成与直刷时考虑现有原料、加工费与单件理智成本。不估算副产品。部分经验、零散升级扣费和按材料分别相加的总理智均为估计。
- 按全部关卡估计材料成本，再在允许范围、开放日与本次预算内选关。平均不足 0.03 件/局的零星掉落不单独驱动作战。候选关卡的单件成本不得高于该材料全局最低估计的 1.6 倍。经验只主动推荐 LS 关。多项收益按每一项的实际缺口截断后相加。这是逐局决策，无法保证整条路线全局最优。
- `ArkRelay.Engine` 用多个局部特征判断画面，执行前要求连续两帧通过并由 MaaCore 再核对主页。识别位置用于验证，操作由 MaaCore 的任务完成。活动签到范围受版本资源限制，出现未知弹窗应手动处理。
- 每局前先撤销已核对状态。仅在确认单局、理智成本、关卡、三星和掉落后写入本地库存，并重新规划。日常领取、基建产物及手动消费不会全部自动入账。库存有变化时请重新扫描。引擎运行在独立子进程中，父进程可请求停止，长时间失去响应时结束子进程。
- 寻访使用动态规划，逐抽追踪尚未获得目标时的六星垫抽分布。曲线显示前 300 抽，预算概率最多测算 600 抽。参考[寻访规则](https://prts.wiki/w/寻访规则)及游戏内对应卡池公告。

## 登录账号后的首次核验

先检查「识别画面」，确认渠道与账号正确。单独扫描仓库并对照几种常用材料，再确认是否合并。执行日常时可分开测试基建、访问和领奖。第一次使用作战建议选择已有稳定代理的 `1-7`，设上限 1 局、预算 6 理智。对照游戏记录、库存增量和剩余理智后，再提高上限。

遇到异常请记录游戏渠道、分辨率、引擎版本、任务名称和停止提示。反馈时遮挡昵称、UID、设备序列号、用户名、本地路径及任何登录信息。
