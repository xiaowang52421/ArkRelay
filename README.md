# 舟策 · ArkRelay

一个以养成目标为起点的《明日方舟》Windows 助手。选择想练的干员，结合仓库与已通关的代理关卡计算缺口，按实际掉落修正下一步。

本仓库正在开发首个预览版。先提交可复现的国服数据、规划和测试，再接入本地桌面端与 [MaaCore](https://github.com/MaaAssistantArknights/MaaAssistantArknights)。在完成设备验证前，请勿把源码快照当作稳定版本。

## 数据

`python tools/catalog.py` 用 Python 3.11+ 从公开数据生成 `data/`。传入 `--refresh` 可刷新下载缓存。当前快照只包含规划所需的名称、属性、数量和样本统计，不含游戏美术、角色台词或玩家数据。各数据源与许可见 [数据说明](data/README.md)。

## 许可与关系

本工具由社区独立开发，与鹰角网络、MAA Team 无隶属或合作关系。源码使用 [AGPL-3.0-only](LICENSE)。第三方软件与数据的权利归各自权利人所有。自动操作可能影响账号，请遵守游戏规则，风险自担。
