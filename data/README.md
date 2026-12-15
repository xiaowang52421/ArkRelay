# 国服规划数据

- `catalog.json` 由 [ArknightsGameData](https://github.com/Kengxxiao/ArknightsGameData/tree/master/zh_CN/gamedata/excel) 的国服表格提取。保留规划用的 ID、名称、职业、分支、部署位置、标签、培养费用、合成数量等事实。游戏相关内容的权利归鹰角网络等权利人所有。
- `stages.json` 中的样本及关卡资料来自[企鹅物流数据统计](https://penguin-stats.io/)，采用 [CC BY-NC 4.0](https://creativecommons.org/licenses/by-nc/4.0/deed.zh-hans)。对国服矩阵按关卡、在用材料、有效时间区间和样本量（至少 100 局）筛选，以「累计掉落量、样本局数」存储，未保留活动限时奖励。数据单独署名，非商业使用。项目的源码许可不变更这些数据的许可。
- 资源关按 [PRTS 常规开放日](https://m.prts.wiki/w/关卡一览/资源收集) 计算，周一至周日记为 1 至 7。国服按 UTC+8 每天 04:00 换日。活动全开需在程序里手动确认。
- 作战记录折算参考 [PRTS 游戏数据基础](https://prts.wiki/w/游戏数据基础)。基础作战记录至高级作战记录依次折算 200、400、1000、2000 点经验。
- `stages.json` 中的 `bounds` 供单局结算核对，与抽样均值 `yields` 分开。采用企鹅物流关卡表的数量上下限及排除值。例如 `5-10` 的固源岩不能是 1 个。低于样本门槛的物品可以校验实际掉落，但不采用小样本均值。每次芯片关只接受一枚芯片或芯片组。
- 龙门币按国服关卡表和 [PRTS 龙门币](https://prts.wiki/w/LMB) 核算。普通三星结算按基础值的 1.2 倍，货物运送及带固定龙门币的主线单独计算。固定龙门币图按相同理智消耗和基础值分组，包括后续章节，若与实机不符会暂停入账。另补充 [AP-5 采购凭证](https://www.dvg.cn/news/129850.html) 20 至 22 张和 [SK-5 家具零件](https://arknights.wiki.gg/wiki/Furniture_Part) 10 件。试算对缺失均值的货币按下限计，托管按识别结果记账。货物运送的龙门币可能缩写为「万」，确认关卡、单局三星与图标后使用该关的固定值。
- `sources.json` 保存生成时间、实际下载地址和原始文件 SHA-256。上游数据会更新，复现同一快照需要对应日期的输入。刷新后请检查差异并运行项目测试。
- `items.index.json` 保存 103 个物品的二值亮度比较、对比度掩码与分区颜色统计。职业芯片另取中心徽记的特征。参考来源为 [ArknightsGameResource](https://github.com/yuanyan3060/ArknightsGameResource/tree/37fea2c1be8dc6a6d0fbcccd2bc955e8f2871fa4/item)，输入地址和 SHA-256 见 `tools/item-sources.json`。仓库与发行包均不附游戏原图。

在项目根目录运行 `dotnet run -c Release --project tests/ArkRelay.WindowsChecks -- --index .local/icons` 可用锁定的参考图再生成特征。命令依次检查摘要，检验 103 个物品在两种图标尺寸和中心偏移下是否仍可区分。日常构建直接读取提交的数值索引。

只计算能明确归属到干员本体的技能与模组。多职业切换的附加形态不合并推断。规划只计确定的合成主产物，不假定加工站副产品或芯片互转。
