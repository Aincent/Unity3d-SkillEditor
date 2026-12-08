# Skill Editor (Unity GraphView)

基于 Python `skill_editor` 移植，UI 使用 **Unity GraphView (UIElements)**，风格参考 UE5 蓝图。

## 入口

**Workflow → 技能编辑器**

## 目录结构

```
Assets/Editor/SkillEditor/
├── Config/action_catalog.json     # 编辑器显示信息
├── Config/skill_graph_nodes.json  # 服务端导出的节点契约（不要手改）
├── DATA_FLOW.md                  # 数据流详细分析（Exec/Data、cache、校验）
├── Data/                         # 数据模型、序列化、校验、模拟
├── Excel/                        # skill_queue 读写（不变）
├── GraphView/                    # GraphView UI（新）
│   ├── SkillEditorWindow.cs      # 主窗口
│   ├── SkillGraphView.cs         # 蓝图画布
│   ├── SkillNodeView.cs          # 节点 + Exec/Data 引脚 + 内联编辑
│   ├── SkillGraphPresenter.cs    # 数据 ↔ 视图同步
│   ├── SkillGraphSearchProvider.cs
│   ├── SkillEdgeConnectorListener.cs
│   ├── SkillEditor.uss           # 主题样式
│   ├── SkillInspectorView.cs     # Details 面板
│   ├── SkillPaletteView.cs
│   └── ...
└── UI/
    └── SkillEditorState.cs       # 编辑器状态持久化
```

## 操作说明

| 操作 | 方式 |
|---|---|
| 平移画布 | 中键 / 右键拖拽空白处 |
| 缩放 | 滚轮 |
| 添加节点 | 左侧 Palette 点击/拖拽 / 画布右键或双击 Create Node / 从引脚拖空线弹出过滤搜索 |
| 引脚显示 | 选中节点显示全部；未选中仅显示已连线端点；拖线时显示相关引脚 |
| Exec 引脚 | **标题栏**左右（UE 风格）；触发器没有入口；条件分支有 true / false、循环有 body / done 两个出口 |
| Return 引脚 | 标题栏右侧、Exec Out 左侧；**仅 1 个**主输出（类型色） |
| 次要 out 字段 | 选中 **Data 边** → 右侧 Inspector 下拉选择 |
| Data 连线 | Return 引脚 → 目标 param 左侧 in |
| Exec 序号 | 执行流连线上显示步骤序号 |
| 内联编辑 | 节点内 bool/enum/int/number 等（未连线的 param） |
| 断开连线 | 右键边 → Break Link |
| 注释框 | 右键或工具栏 Add Comment |
| 对齐 | 多选后右键 Align/Left、Align/Top 或工具栏 |
| 聚焦选中 | 工具栏 Frame Selection 或快捷键 **F** |
| 复制粘贴 | Ctrl+C / Ctrl+V 复制选中子图 |
| Palette 搜索 | 左侧面板顶部搜索框 |
| 校验高亮 | Validate 后错误/警告节点左侧色条标红/标黄 |
| Console | 可选中复制（Ctrl+C）；**Copy All**；右键 Copy / Select All / Focus Node |
| 编辑参数 | 节点内联 或 右侧 Inspector |
| 删除 | 选中节点或边，Delete |
| 保存 Excel | 右侧「保存技能到 Excel」 |

## 数据流

完整说明见 **[DATA_FLOW.md](./DATA_FLOW.md)**。

| 类型 | 含义 |
|---|---|
| **Exec 边** | 执行顺序。效果节点、写变量、循环必须接在 Exec 链上 |
| **Data 边** | 上游输出 `out` → 下游输入 `in`；**out 必填** |

- 节点、端口、类型以服务端导出的 `Config/skill_graph_nodes.json` 为准（服务端 `lua tools/export_node_contract.lua`
  重新导出后覆盖，再点 **Refresh Catalog**）；`Config/action_catalog.json` 只放显示信息（分类、枚举选项、默认值、中文标签）
- 纯计算节点（常量 / 取值 / 数学 / 逻辑 / 选目标 / 列表 / 读变量）可以**不接 Exec、只连 Data 边**，用到时按需计算
- 端口类型：`number` / `bool` / `string` / `entity` / `entity_list` / `any`；实体要连到 `target_uuid`，不能连 `target` / `entity`（那是枚举）
- 8002 循环有 `body` / `done` 两个 Exec 出口；循环体只能从 `done` 离开
- 8000 条件分支有 `true` / `false` 两个 Exec 出口（if / else）；其余条件节点为假时只拦下下游
- 表现节点 9000–9002 必须接在 Exec 链上；触发器只列本事件有值的输出，其余入口字段用 7044 取
- Return 引脚默认对应默认出口；类型不符时自动换成类型相符的输出，其他输出在 **Data 边 Inspector** 选
- 带 `*` 的参数必填（连线或填值）；不常用的参数（`target_uuid` / `targets` / `select` / `join` …）选中节点后才显示
- **Validate** 规则与服务端 `graph_compiler.lua` 一致
- **Export Case**：导出服务端技能图用例（Lua），用 `lua tools/run_graph_cases.lua` 拿真实的逐节点执行记录；**Run** 只是本地粗略模拟

## 数据落地

`skill_queue` 页签 `id/desc/nodes/exec/data` 紧凑 JSON，键名与服务端 `SkillQueue` 一致（小写 `id` / `actionType` / `params` / `from` / `to` / `port` / `in` / `out`）。  
旧版本存的大写键（`Id` / `ActionType` / `From` …）仍能打开，再保存一次即转为小写。  
Quick Save / Export JSON 额外保存 `layout` 节点坐标。

## 依赖

- Newtonsoft.Json
- EPPlus（`Assets/Editor/StoryEditor/Tools/Dll/EPPlus.dll`）
- UnityEditor.Experimental.GraphView
