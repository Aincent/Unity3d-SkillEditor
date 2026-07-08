# Skill Editor (Unity GraphView)

基于 Python `skill_editor` 移植，UI 使用 **Unity GraphView (UIElements)**，风格参考 UE5 蓝图。

## 入口

**Workflow → 技能编辑器**

## 目录结构

```
Assets/Editor/SkillEditor/
├── Config/action_catalog.json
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
| Exec 引脚 | **标题栏**左右（UE 风格） |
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

完整分析见 **[DATA_FLOW.md](./DATA_FLOW.md)**（含 action_catalog 输出配置表、数据流连线流程、校验与 combat_mgr 对齐）。

| 类型 | 含义 |
|---|---|
| **Exec 边** | 执行顺序；纯计算节点也必须在 Exec 链上 |
| **Data 边** | 已执行节点的 `cache[out]` → 下游 `params[in]`；**out 必填** |

- 数据源必须在 Exec 顺序上 **先于** 消费者执行
- Return 引脚默认 `outputs[].default:true`；次要 out 在 **Data 边 Inspector** 选择
- `7010 EntityAttr` 可读运行时字段 `tick_count` / `step_index` / `skill_id`（buff 周期图）
- `1100 Compare` / `8000 If`：`result=false` 阻断下游 Exec
- **actionType 以 `Config/action_catalog.json` 为准**；不在 catalog 中的 type 会 Validate 报错
- 加载时仅规范化 data 边（空 `out` 补默认、合并重复边），**不**自动改写 actionType

## 数据落地

与 Python 版一致：`skill_queue` 页签 `id/desc/nodes/exec/data` 紧凑 JSON。  
Quick Save / Export JSON 额外保存 `layout` 节点坐标。

## 依赖

- Newtonsoft.Json
- EPPlus（`Assets/Editor/StoryEditor/Tools/Dll/EPPlus.dll`）
- UnityEditor.Experimental.GraphView
