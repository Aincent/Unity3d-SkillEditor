# SkillEditor 数据流分析

> 本文档基于当前代码库（对齐 `combat_mgr` `ActionFlow._run_graph_nodes`）整理，侧重 **Exec / Data 双轨模型**、持久化格式与编辑器 UI 映射。
>
> **actionType 以 `Config/action_catalog.json` 为准**；文中旧号段表格（1002/5038/7300 等）仅供历史参考，Editor 不做自动改写，未知 type 由 `SkillValidator` 报错。

## 1. 设计原则

SkillEditor 采用与 UE 蓝图类似的 **双轨图**：

| 轨道 | 存储 | 语义 | 是否决定执行顺序 |
|------|------|------|------------------|
| **Exec** | Excel `exec` 列 / 内存 `SkillEdgeKind.Exec` | 节点何时被 `run` | 是 |
| **Data** | Excel `data` 列 / 内存 `SkillEdgeKind.Data` | 已执行节点输出如何注入下游参数 | 否（但源必须先于消费者在 Exec 序中执行） |

**关键约束（与 runtime 一致）：**

1. 所有可执行节点（含 Pure/ValueNode）必须在 **Exec 可达链** 上。
2. Data 边 **不触发** 节点执行；只在源节点 **Exec 跑完后** 把 `cache[from][out]` 写入下游的 `injected[to][in]`。
3. Data 边的 `out`（Editor 内 `SourceParam`）**必填**，且必须是源节点 catalog `output_keys` 之一。
4. **不存在**「悬空 ValueNode 子图」——仅连 Data、不进 Exec 的节点在 runtime 永远不会产生 cache。

---

## 2. 与 combat_mgr 的对齐关系

```
combat_mgr                          SkillEditor
─────────────────────────────────────────────────────────
skill_graph.exec                    SkillGraph.Edges (Exec)
skill_graph.data                    SkillGraph.Edges (Data)
runtime_ctx.params[node_idx]        injected[nodeId]
runtime_ctx.cache[node_idx]         cache[nodeId]
inject_data_edges()                 SkillGraphExecutor.InjectDataEdges()
NodeOutput.to_payload               NodePayloadNormalizer.ToCachePayload()
action_flow._run_graph_nodes BFS    SkillGraphExecutor.Simulate BFS
```

服务端参考：`F:\Server\modserver\service\combat_mgr\action_flow.lua`  
编辑器模拟：`Assets/Editor/SkillEditor/Data/SkillGraphExecutor.cs`

---

## 3. 运行时状态机（编辑器 Simulate / 服务端 run）

每轮图执行维护三类 per-node 状态：

```
static params     ← 节点 JSON 配置（SkillNode.Params）
injected params   ← 来自 Data 边、尚未 run 前合并进去的值
cache (payload)   ← 节点 run 完成后的输出表
```

### 3.1 单步流程

```mermaid
flowchart TD
    A[从 Exec BFS 队列取 nodeId] --> B{Trigger?}
    B -->|是| C[cache=空, 跳过 run, 传播 Exec]
    B -->|否| D[merged = static.Params ∪ injected]
    D --> E[SkillNodeSimulator.RunNode → cache]
    E --> F[InjectDataEdges 全量扫描 data 边]
    F --> G[更新 prev_value 若 cache.value 存在]
    G --> H{1100 且 value=false?}
    H -->|是| I[不传播下游 Exec]
    H -->|否| J[递减 indegree, 子节点入队]
```

对应代码：`SkillGraphExecutor.Simulate`

### 3.2 inject 规则

每条 data 边 `{ from, out, to, in }`：

```
若 cache[from][out] 非 null
  → injected[to][in] = cache[from][out]
```

- 每个节点执行后 **全量扫描** 所有 data 边（与 combat_mgr 相同，O(E×N)）。
- 同一 `to.in` 被多条边写入时，**后执行的源节点** 覆盖先前的值（Validate 会 Warning）。

### 3.3 节点执行时参数合并

```
mergedParams = node.Params（静态）覆盖合并 injected[nodeId]（动态）
```

下游节点 **真正 run 时** 才读取 merged；上游 inject 发生在上游 run **之后**，因此消费者 run 时 injected 已包含最新值。

---

## 4. Cache / Payload 结构

### 4.1 标准化（对齐 node_output.lua）

`SkillNodeSimulator` 返回 raw dict → `NodePayloadNormalizer.ToCachePayload`：

| 字段 | 含义 |
|------|------|
| `value` | 主值（与 `result` 同步写入） |
| `result` | 数学/数据源节点常用主值 |
| `heal_value` / `stack` / `rate` / … | Effect 节点业务字段 |
| `error` | 执行错误 |

Pure 节点示例（Mul 7302）：`{ result: 150, value: 150 }`  
Effect 节点示例（1003）：`{ heal_value: 10, value: 10 }`

### 4.2 outputs[]（原 output_keys / primary_output_key）

定义于 `action_catalog.json` 的 `outputs` 数组，解析见 `ActionOutputRegistry`：

```json
"outputs": [
  { "key": "heal_value", "type": "int", "default": true },
  { "key": "target_uuid", "type": "string" }
]
```

| 字段 | 作用 |
|------|------|
| **`key`** | data 边 `Out` / cache 字段名（Runtime 只认此字符串） |
| **`type`** | Editor 引脚类型、连线兼容、Inspector 显示 |
| **`default: true`** | Editor 拖线默认 Out、Return 引脚、加载时补空 out（**Runtime 不读**） |

旧 catalog 的 `output_keys` + `primary_output_key` 加载时自动转为 `outputs[]`。

未配置 `outputs` 时使用 `ActionOutputRegistry` 内置表（Const/Math 等默认 `{ key: result, default: true }`）。

### 4.3 action_catalog.json 数据流相关字段

除 `action_type` / `displayName` / `params` 外，与数据流直接相关的 catalog 字段如下：

| 字段 | 类型 | 必填 | 说明 |
|------|------|------|------|
| `output_keys` | `string[]` | 否 | 显式声明 cache 可输出字段；不写则用 `ActionOutputRegistry` 内置表 |
| `primary_output_key` | `string` | 否 | 主 Return 引脚对应字段；必须是 `output_keys` 成员之一 |
| `params.<key>.type` | `string` | — | 决定 param 左 in 引脚类型（`int`/`number`/`bool`/…）及连线兼容性 |
| `params.<key>.required` | `bool` | — | `true` 且无静态值时，Validate 要求有 data 注入或默认值 |
| `param_name_map` | `object` | 否 | 中文显示名 → param key；**不影响** data 边 `in` 字段名（始终用英文 key） |
| `use_prev_step_value` | `bool` param | — | **已废弃**；runtime 未实现，Validate 会 Warning |

**当前 catalog 中显式写了 `output_keys` 的节点（其余走内置表）：**

```json
// 1002 AddSkillBuff — 仅 output_keys，无 primary → 推断为 stack
"output_keys": ["stack", "rate", "buff_applied", "skill_list", "target_uuid", "reason", "value", "result"]

// 1003 ApplyHeal
"output_keys": ["heal_value", "target_uuid", "value", "result"],
"primary_output_key": "heal_value"

// 1100 ConditionTime
"output_keys": ["value", "result"],
"primary_output_key": "value"
```

**新增 Action 时 catalog 配置建议：**

1. 若 compute 返回多个业务字段（如 buff 的 `stack`/`rate`），在 JSON 写全 `output_keys`。
2. UI 默认拖线用哪个字段，写 `primary_output_key`（通常是最常用的那个，如 `heal_value`）。
3. 纯数学/常量节点可不写（内置表已覆盖 7xxx）。
4. Trigger 不写 `output_keys`（无 Return 引脚）。

### 4.4 全量 action_type 输出配置表

下表 **Primary** 列：catalog 显式值，或 `(推断)` 表示 `GetDefaultOutputKey` 结果。  
**Port 类型** 由 `ResolveOutputPortType(def, key)` 决定 Return 引脚颜色/兼容性。

#### Action / Condition

| actionType | 名称 | output_keys（有效集合） | Primary | 典型 cache 字段 |
|------------|------|-------------------------|---------|-----------------|
| 1002 | AddSkillBuff | stack, rate, buff_applied, skill_list, target_uuid, reason, value, result | **(推断) stack** | stack, rate, buff_applied, … |
| 1003 | ApplyHeal | heal_value, target_uuid, value, result | **heal_value** | heal_value, target_uuid |
| 1100 | ConditionTime | value, result | **value** | value (bool) |

#### ValueNode — Constant (7000–7005)

| actionType | 名称 | output_keys | Primary | cache |
|------------|------|-------------|---------|-------|
| 7000 | ConstInt | value, result | result | `{ value, result }` |
| 7001 | ConstNumber | value, result | result | 同上 |
| 7002 | ConstBool | value, result | result | 同上 |
| 7003 | ConstString | value, result | result | 同上 |
| 7004 | ConstEnum | value, result | result | 同上 |
| 7005 | ConstListInt | value, result | result | 同上 |

#### ValueNode — Context (7100–7103)

| actionType | 名称 | output_keys | Primary | 说明 |
|------------|------|-------------|---------|------|
| 7100 | GetSkillId | value, result | result | 读 Run Context |
| 7101 | GetSkillLevel | value, result | result | 读 skillLevel |
| 7102 | GetStepIndex | value, result | result | 读 stepIndex |
| 7103 | PrevValue | value, result | result | 读 **上一 Exec 步** prev_value，非 data 边 |

#### ValueNode — Source (7202–7221)

| actionType | 名称 | output_keys | Primary | 常用 data in |
|------------|------|-------------|---------|--------------|
| 7202 | RandomInt | result, value | result | min, max |
| 7203 | RandomNumber | result, value | result | min, max |
| 7210 | GetEntityAttrInt | result, value | result | entity, attr |
| 7211 | GetEntityAttrNumber | result, value | result | entity, attr |
| 7220 | GetConfigAttrInt | result, value | result | table, row, field |
| 7221 | GetConfigAttrNumber | result, value | result | table, row, field |

#### ValueNode — Math-Logic (7300–7311)

| actionType | 名称 | output_keys | Primary | 常用 data in |
|------------|------|-------------|---------|--------------|
| 7300 | Add | result, value | result | a, b |
| 7301 | Sub | result, value | result | a, b |
| 7302 | Mul | result, value | result | a, b |
| 7303 | Div | result, value | result | a, b |
| 7304 | Min | result, value | result | a, b |
| 7305 | Max | result, value | result | a, b |
| 7306 | Clamp | result, value | result | x, min, max |
| 7307 | Compare | result, value | result | a, b（out 类型 bool） |
| 7308 | And | result, value | result | a, b（bool） |
| 7309 | Or | result, value | result | a, b（bool） |
| 7310 | Not | result, value | result | x（bool） |
| 7311 | Select | result, value | result | cond, a, b |

#### Trigger（无 data 输出）

| actionType | 名称 | output_keys | Return 引脚 |
|------------|------|-------------|-------------|
| 100 | SkillStart | ∅ | 无 |
| 5003 | RoundOver | ∅ | 无 |
| 5028 | HpTrigger | ∅ | 无 |
| 5038 | OnSkillReleaseEntity | ∅ | 无 |

### 4.5 output_key → 引脚类型（ResolveOutputPortType）

Return 引脚与 data 边兼容性据此判定（与目标 param `type` 比对）：

| output_key / 条件 | 引脚类型 |
|-------------------|----------|
| `buff_applied` | bool |
| `skill_list` | list_int |
| `target_uuid`, `reason` | string |
| 7307/7308/7309/7310/1100 的 `value`/`result` | bool |
| 其余 | number（含 int 与 number 互连） |

**类型兼容规则**（`SkillPortTypes.AreDataTypesCompatible`）：

- 完全相同 → 可连
- `int` / `number` / `float` / `double` 互相可连
- 空类型 → 视为兼容（宽松）

### 4.6 param 作为 Data 边 `in` 端点

data 边的 **`in`** 必须等于目标节点 catalog `params` 的 **英文 key**（不是 `param_name_map` 里的中文名）。

| 节点 | 常用 data in 参数 | type | required |
|------|-------------------|------|----------|
| 1002 AddSkillBuff | `stack`, `rate` | int | false |
| 1003 ApplyHeal | `heal_value` | int | **true** |
| 7300–7305 | `a`, `b` | number | false |
| 7306 Clamp | `x`, `min`, `max` | number | false |
| 7311 Select | `cond`, `a`, `b` | bool / number | false |
| 7210/7211 | `entity`, `attr` | enum / string | entity+attr required |
| 7220/7221 | `table`, `row`, `field` | string | 均 required |

**Effect 节点 params 里与 output 同名的字段**（如 1003 的 `heal_value`）：既可静态填值，也可被 data 边 inject 覆盖。

### 4.7 废弃配置

| 配置 | 状态 | 替代方案 |
|------|------|----------|
| `use_prev_step_value` (1002) | 废弃 | 用 **7103 PrevValue** 节点或显式 data 边 |
| `ValuePath` (SkillEdge 模型字段) | 未使用 | 忽略 |
| 空 `out` 的 data 边 | 加载时规范化 | `SkillGraphMigrator.NormalizeDataEdges` 补 catalog 默认 out |

---

## 5. 三种传值机制对比

| 机制 | 配置方式 | 时机 | 适用场景 |
|------|----------|------|----------|
| **静态 param** | 节点内联 / Inspector | run 前即存在 | 常量配置 |
| **Data 边** | Return → param in + out 字段 | 源节点 Exec **之后** inject | 公式、动态 rate/heal_value |
| **prev_value** | 节点 7103 PrevValue | 读上一 **Exec 步** 的 `cache.value` | 链式「上一步结果」 |
| ~~use_prev_step_value~~ | catalog 遗留 bool | **已废弃**（runtime 未实现） | 勿用 |

`prev_value` 更新条件：当前步 cache 含 `value` 键（见 `SkillGraphExecutor` `[prev]` 日志）。

---

## 6. Exec 特化语义

### 6.1 Trigger 节点（100 / 5003 / 5028 / 5038）

- 进入 BFS 队列，但 **不 run**（`cache = {}`）。
- 仍传播 Exec 下游（trigger 根在服务端由 `init_triggers` 单独绑定事件）。

### 6.2 ConditionTime（1100）

- run 后若 `cache.value == false`，**不递减**下游 indegree → 下游永不入队。
- 这是 **Exec 分支**，不是 Data 条件。

### 6.3 Exec 顺序

由 `SkillGraphTopology.BuildExecPlan` 做 Kahn BFS，与 simulate 使用相同序：

- 根：indegree=0 的节点
- 同层 tie-break：节点创建顺序 → id 字符串

Data 校验要求：`BfsIndex(from) < BfsIndex(to)`，否则 Error。

---

## 7. 持久化格式

### 7.1 Excel `skill_queue` 页签

| 列 | 内容 |
|----|------|
| `nodes` | `[{id, actionType, params}]` 紧凑 JSON |
| `exec` | `[{from, to}]` |
| `data` | `[{from, to, in, out}]` — **`out` 不可为空** |

`SkillSerializer.GraphToDto` 映射：

- Data 边：`In` ← `ToParam`，`Out` ← `SourceParam`

### 7.2 Quick Save / Export JSON

额外包含 `layout`（节点坐标）与 `meta`；**不影响** runtime。

### 7.3 图规范化（加载时）

`SkillGraphMigrator.MigrateGraph` 仅做 data 边整理，**不修改 actionType**：

- `NormalizeDataEdges`：若 `SourceParam` 为空，补为 catalog 默认 out
- `DeduplicateDataLinks`：合并同一 `(from, to, in)` 的重复 data 边

---

## 8. 编辑器 UI 与数据模型的映射

### 8.1 引脚布局（UE 风格）

```
[● Exec In]   节点标题   [● Return] [● Exec Out]
  [●] param_a  [editor]
  [●] param_b  [editor]
```

| UI 引脚 | 模型字段 | 说明 |
|---------|----------|------|
| Exec In/Out | `SkillEdgeKind.Exec` | 标题栏 |
| Return（PrimaryOutput） | Data 边 `SourceParam` = `primary_output_key` | 仅显示 1 个；tooltip 含真实字段名 |
| Param 左 in | Data 边 `ToParam` | 与 catalog param 名一致 |

### 8.2 次要 out 字段

节点上 **不** 为每个 `output_keys` 显示引脚。  
选中 **Data 边** → 右侧 Inspector `Out (cache 字段)` 下拉切换（`SkillInspectorView.BindDataEdge`）。

### 8.3 引脚可见性

`SkillPinVisibility`：

- 未选中：仅显示已连线的 Exec / Data 端点
- 选中节点 / 拖线中：显示相关引脚

---

## 9. 数据流连线操作流程

本节描述编辑器内从「拖线」到「落盘 JSON」的完整路径。

### 9.1 前置条件

1. **先连 Exec**：源节点与消费者必须在同一条 Exec 可达链上；否则 Validate 报 Error。
2. **源节点有 Return**：Trigger 无 Return；其余非 Trigger 节点在标题栏右侧有 Return 引脚。
3. **Exec 顺序**：源 BfsIndex 必须小于目标（源先执行，run 后才有 cache 可 inject）。

### 9.2 三种连线入口

```mermaid
flowchart LR
    A[Return DataOut] -->|正向拖线| B[param in DataIn]
    C[param in DataIn] -->|反向拖线| D[Return DataOut]
    E[任意引脚松手] --> F[Search 创建节点]
    F --> G[TryAutoConnect 自动连]
```

| 方式 | 操作 | 结果 |
|------|------|------|
| **A. Return → param in** | 从源标题栏 **Return** 拖到目标参数行左侧 in 引脚 | 最常见；`out` = `primary_output_key` |
| **B. param in → Return** | 从目标 in 反向拖到源 Return | 等价于 A；自动匹配类型兼容的第一个 in |
| **C. Search _spawn** | 从引脚拖出松手 → 搜索窗选节点 | 在鼠标位置创建节点并 `TryAutoConnect` |

Search 筛选规则（`SkillGraphSearchProvider.MatchesPinFilter`）：

- 从 **DataOut** 拖出：只显示存在 **类型兼容 param in** 的节点
- 从 **DataIn** 拖出：只显示 **Return 输出类型兼容** 且非 Trigger 的节点

### 9.3 连线创建时序（代码路径）

```
用户 ConnectTo(output, input)
  → OnGraphViewChanged(edgesToCreate)
  → AddEdgeToModel(edge)
       outputMeta.Role == DataOut → sourceParam = outputMeta.ParamKey  // 即 primary_output_key
       UpsertDataLink(fromId, toId, toParam=in的key, sourceParam)
  → edge.userData = SkillEdge 模型
  → RefreshAllParamLabels()   // param 行显示 (linked)
  → GraphChanged → 可触发 Validate
```

**写入模型的 SkillEdge 字段：**

| 字段 | 来源 | 持久化 JSON |
|------|------|-------------|
| `FromId` | Return 所在节点 id | `from` |
| `ToId` | param in 所在节点 id | `to` |
| `ToParam` | in 引脚 `ParamKey`（catalog param 名） | `in` |
| `SourceParam` | Return 引脚 `ParamKey`（默认 primary） | `out` |
| `EdgeKind` | `Data` | （data 数组项） |

示例落盘：

```json
{ "from": "n_a1b2c3d4", "to": "n_e5f6g7h8", "in": "heal_value", "out": "result" }
```

### 9.4 修改次要 out 字段

节点 UI **只显示一个 Return**（对应该节点 `primary_output_key`）。若需连 `stack`/`rate` 等非主字段：

1. 先用 Return 拖线（或任意兼容 in）建立 data 边
2. **单击选中绿色 Data 边**（不要只选中节点）
3. 右侧 Inspector → **Out (cache 字段)** 下拉切换
4. `edge.SourceParam` 更新 → Validate 重跑 → 保存时 `out` 字段变化

> 1002 AddSkillBuff：`primary` 推断为 `stack`；连 `rate` 时拖线后改 Inspector 为 `rate`。

### 9.5 删除与替换

| 操作 | 行为 |
|------|------|
| 选中 Data 边 + Delete | `RemoveDataLink(from, to, toParam, sourceParam)` |
| 同一 `(from, to, in, out)` 再连 | `UpsertDataLink` 先删后加，不重复 |
| 同一 `to.in` 不同 `from` | 允许多条边；runtime **后执行源覆盖**（Validate Warning） |

### 9.6 UI 反馈

| 状态 | 表现 |
|------|------|
| param 已连 data | 行内编辑器隐藏，显示 `(linked)` |
| 选中节点 | 相关 Exec/Data 引脚可见 |
| 拖线中 | 兼容引脚高亮；不兼容不可连 |
| Data 边 | 绿色 `skill-data-edge`，颜色随 in param 类型 |
| Validate 失败 | 边/节点标红，Console 与 Validation 面板提示 |

### 9.7 完整示例：动态 heal_value

**目标**：`ApplyHeal.heal_value = GetConfig(base) * Mul(factor)`

**步骤：**

1. **Exec 链**：`Start → GetConfigAttrNumber → Mul → ApplyHeal`（标题栏 Exec Out/In 串联）
2. **Data ①**：`GetConfig.Return` → `Mul.a`（自动 `out=result`）
3. **Data ②**：`Mul.Return` → `ApplyHeal.heal_value`（`out=result`, `in=heal_value`）
4. **Run Simulate**：Console 应出现  
   `[inject][n_cfg.result -> n_mul.a]`  
   `[inject][n_mul.result -> n_heal.heal_value]`
5. **Save Excel**：`data` 列含上述两条 JSON

**若需 Buff 概率：**

1. Exec 链经过 `RandomInt` 与 `AddSkillBuff`
2. `RandomInt.Return → AddSkillBuff.rate`
3. 选中该边，Inspector 确认 `out=result`（默认即可）

### 9.8 连线检查清单

- [ ] 计算节点在 Exec 链上且位于消费者 **之前**
- [ ] Data 边 `out` 非空且在源节点 `output_keys` 内
- [ ] Data 边 `in` 等于目标 param 英文名
- [ ] 必填 param（如 `heal_value`）有静态值 **或** data 注入
- [ ] 未使用 `use_prev_step_value`
- [ ] Save 后 Excel `data` 列每条含 `"out":"..."`

---

## 10. 校验规则摘要（Validate）

| 级别 | 规则 |
|------|------|
| **Error** | 缺 Exec 边；Exec 环；节点不在 Exec 可达链 |
| **Error** | data 缺 `in` / 缺 `out`；`out` 不在 `output_keys` |
| **Error** | data 源/目标不在 Exec 链；源 BfsIndex ≥ 目标 |
| **Error** | 必填 param 既无静态值也无 data 注入 |
| **Warning** | 同一 `to.in` 多条 data 写入 |
| **Warning** | out/in 类型可能不兼容 |
| **Warning** | `use_prev_step_value=true` |
| **Warning** | Exec 孤立节点 |

---

## 11. 推荐构图模式

### 11.1 动态治疗量

```
[Start] ─exec─→ [GetConfig base] ─exec─→ [Mul] ─exec─→ [ApplyHeal]
                      │                      │
                      └── data(out=result,in=a) ┘
                      Mul ── data(out=result, in=heal_value) ──→ ApplyHeal
```

### 11.2 Buff 概率（次要 out）

1. Return 默认连 `rate`（或 Inspector 把 out 改为 `rate`）
2. `AddSkillBuff` 的 `stack` 仍可用边 Inspector 选 out=`stack`

### 11.3 反模式

| 反模式 | 后果 |
|--------|------|
| ValueNode 只连 Data、不连 Exec | cache 永远空，inject 无效 |
| 兄弟分支：消费者先于源执行 | Validate Error（BfsIndex） |
| 空 `out` 保存到 Excel | Validate Error；旧图靠 Migrator 补 |
| 依赖 `use_prev_step_value` | runtime 不生效 |

---

## 12. 模块索引

| 模块 | 路径 | 职责 |
|------|------|------|
| 执行模拟 | `Data/SkillGraphExecutor.cs` | BFS + inject + prev + 1100 阻断 |
| 节点求值 | `Data/SkillNodeSimulator.cs` | 各 actionType compute |
| Payload | `Data/NodePayloadNormalizer.cs` | cache 形状 |
| 输出 schema | `Data/ActionOutputRegistry.cs` | output_keys / primary |
| Exec 拓扑 | `Data/SkillGraphTopology.cs` | BFS 序、可达性 |
| 校验 | `Data/SkillValidator.cs` | 图合法性 |
| 序列化 | `Data/SkillSerializer.cs` | Excel/JSON DTO |
| 图规范化 | `Data/SkillGraphMigrator.cs` | 空 out 补全、data 边去重 |
| 节点 UI | `GraphView/SkillNodeView.cs` | 标题栏 Exec/Return |
| 边 Inspector | `GraphView/SkillInspectorView.cs` | Out 字段下拉 |
| Catalog | `Config/action_catalog.json` | action 定义 |

---

## 13. Console 日志约定（Run）

| 前缀 | 含义 |
|------|------|
| `[exec][step=N]` | 第 N 步执行，含 merged params 与 cache |
| `[inject][from.out -> to.in]` | inject 成功 |
| `[prev] updated=` | prev_value 更新 |
| `[exec][trigger]` | Trigger 跳过 run |
| `[exec][id] condition false` | 1100 阻断下游 |
| `[warn][id] 未进入 Exec 队列` | 不可达或条件阻断 |

Run Context 字段：`skillLevel`、`stepIndex`、`tickCount`（1100）、`seed`、`caster/target attrs JSON`、`config JSON`。

---

## 14. 已知限制

1. **编辑器 Simulate ≠ 完整战斗**：Effect 节点不做真实 ECS（如 attach_buff），仅产出 cache 日志。
2. **inject 全量扫描**：大图性能与 combat_mgr 相同，未做按 from 索引优化。
3. **`ValuePath`**：模型字段保留，combat_mgr 与当前 inject **均未使用**。
4. **Trigger 事件**：编辑器不模拟事件触发，仅 Exec 跳过 run。

---

## 15. 相关文档

- 操作速查：`README.md`
- 服务端架构：`F:\Server\modserver\service\combat_mgr\ARCHITECTURE.md` §6
