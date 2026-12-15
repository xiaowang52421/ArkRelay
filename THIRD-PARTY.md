# 第三方组件与数据

舟策由社区独立开发，与鹰角网络、MAA Team、企鹅物流数据统计没有隶属或合作关系。[舟策源码](https://github.com/xiaowang52421/ArkRelay)按 [AGPL-3.0-only](LICENSE) 提供。每个发布版对应仓库的同名标签，构建脚本位于 `tools/`。

## 运行组件

- Windows 包内附 .NET 10 运行时与 Windows Desktop 组件，来自 [dotnet/runtime](https://github.com/dotnet/runtime) 与 [dotnet/windowsdesktop](https://github.com/dotnet/windowsdesktop)，采用 MIT 许可。相应许可和第三方声明在发行包的 `licenses/`。
- [Microsoft Edge WebView2 SDK](https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.4402.50) 1.0.4402.50 提供 Windows UI 桥接，SDK 许可和声明在发行包的 `licenses/`。系统 WebView2 Runtime 需单独具备。
- 安装程序使用 [NSIS](https://nsis.sourceforge.io/Download) 3.13 构建。安装器及压缩组件的许可见 `licenses/NSIS-COPYING.txt`。
- 识别和执行使用 MAA Team 的 [MaaAssistantArknights v6.23.4](https://github.com/MaaAssistantArknights/MaaAssistantArknights/tree/v6.23.4)，遵循 [AGPL-3.0](https://github.com/MaaAssistantArknights/MaaAssistantArknights/blob/v6.23.4/LICENSE) 与上游[使用条款](https://github.com/MaaAssistantArknights/MaaAssistantArknights/blob/v6.23.4/terms-of-service.md)。舟策的公开发行包不捆绑 MaaCore 或其模板，用户可通过设置页下载或导入官方原版 ZIP。
- [Android SDK Platform-Tools](https://developer.android.com/tools/releases/platform-tools?hl=zh-cn) 由用户自行提供。舟策只调用所选工具，不分发 ADB。
- [ONNX Runtime](https://github.com/microsoft/onnxruntime) 1.31.1 在本机执行 CPU 推理，采用 MIT 许可。其许可与第三方声明在发行包 `licenses/` 中。
- 中文文字检测和识别使用 [PaddleOCR](https://github.com/PaddlePaddle/PaddleOCR) 的 PP-OCRv4 模型，由 [RapidOCR](https://github.com/RapidAI/RapidOCR) 转为 ONNX。构建时从 [rapidocr-onnxruntime 1.4.4](https://pypi.org/project/rapidocr-onnxruntime/1.4.4/) 取出原始权重，校验包和两个模型的 SHA-256，见 [TextModels.targets](tools/TextModels.targets)。模型按 [Apache-2.0](licenses/Apache-2.0.txt) 分发。发行包不需要 Python。

## 数据

仓库和结算物品特征的参考来源为 [ArknightsGameResource](https://github.com/yuanyan3060/ArknightsGameResource/tree/37fea2c1be8dc6a6d0fbcccd2bc955e8f2871fa4)，上游仓库按 AGPL-3.0 发布，游戏素材归原权利人所有。舟策只分发自行计算的数值特征，生成说明见 [data/README.md](data/README.md)。

《明日方舟》的名称、设定及其他游戏内容归相应权利人所有。国服养成数据来自 [ArknightsGameData](https://github.com/Kengxxiao/ArknightsGameData)。掉落数据来源为[企鹅物流数据统计（penguin-stats.io）](https://penguin-stats.io/)，经筛选、聚合用于规划，按 [CC BY-NC 4.0](https://creativecommons.org/licenses/by-nc/4.0/deed.zh-hans) 非商业使用。详见[数据说明](data/README.md)与[输入摘要](data/sources.json)。
