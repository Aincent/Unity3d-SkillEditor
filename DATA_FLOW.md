# SkillEditor 数据流

> 对齐 `combat_mgr` 当前实现：`graph_compiler.lua`（编译检查）、`graph/node_ports.lua`（端口）、
> `ARCHITECTURE.md` 第六节（图配置模型）。节点编号、端口、类型一律以服务端导出的
> `Config/skill_graph_nodes.json` 为准。

## 1. 两份配置，各管一件事

| 文件 | 谁维护 | 内容 |
|------|--------|------|
| `Config/skill_graph_nodes.json` | 服务端导出，**不要手改** | 节点编号、名字、执行方式（trigger / exec / pure）、exec 出口、输入输出端口与类型、required / optional、通用端口、连线规则 |
| `Config/action_catalog.json` | 编辑器 | 显示信息：分类目录、参数控件类型、枚举选项、默认值、中文标签、说明、哪些参数不常用 |

更新契约：在服务端 `service/combat_mgr` 目录执行 `lua tools/export_node_contract.lua`，把
`docs/skill_graph_nodes.json` 覆盖到 `Config/skill_graph_nodes.json`，编辑器里点 **Refresh Catalog**。

加载时 `ActionCatalogLoader.ApplyContract` 用契约校正 catalog：

- 契约有而 catalog 没写的节点 / 输入，自动补上（控件按端口类型给），所以服务端新增节点后编辑器立刻能用，
  之后再到 catalog 里补枚举选项和中文标签。
- 端口类型、required、optional、输出列表、exec 出口全部取契约的值，catalog 里写了也会被覆盖。
- catalog 里有、契约里没声明成端口的参数（如触发器的过滤参数 `skill_id`）只能填静态值，不出输入引脚。
- catalog 里有、契约里没有的节点：服务端建不出来，Validate 报错。

没有契约文件时编辑器仍能工作，但不做端口校验。

## 2. 图的落地格式

与服务端 `SkillQueue` 一致，键名全小写：

```json
{
  "nodes": [ { "id": "n1", "actionType": 2001, "params": { "value": 100 } } ],
  "exec":  [ { "from": "loop", "to": "n1", "port": "body" } ],
  "data":  [ { "from": "sel", "out": "targets", "to": "loop", "in": "targets" } ]
}
```

- Excel `skill_queue` 页签的 `nodes` / `exec` / `data` 三列各存一段紧凑 JSON。
- `port` 只有多出口节点的出边带：8002 循环 `body`（每项执行一次）/ `done`（循环结束后，不写等于 done）；
  8000 条件分支 `true`（条件成立时走，不写等于 true）/ `false`（条件不成立时走；节点报错或缺值时都不走）。
- 值为空（null 或空字符串）的参数不导出：服务端按「有没有这个键」判断是否配置（7002 字符串常量除外）。
- Quick Save / Export JSON 另带 `layout`（节点坐标）与 `meta`，不影响运行。
- 读取不区分键名大小写，旧版本存的 `Id` / `ActionType` / `From` / `Out` 仍能打开；**再保存一次就变成小写**
  （旧版本写出的大写键服务端读不到）。

## 3. 两种边

| 边 | 含义 |
|----|------|
| **Exec** | 谁执行完后轮到谁。条件类节点主值为 false 时拦下下游 |
| **Data** | 上游输出 `out` → 下游输入 `in`。下游执行前取值 |

节点按执行方式分三种（契约 `exec_kind`）：

| 执行方式 | 节点 | 规则 |
|----------|------|------|
| `trigger` | 100–113 触发器 | 被动图的根节点，没有 exec 入口；只列本事件有值的入口输出（如受击有 damage，开战没有；全部字段用 7044 取），没有主值 |
| `exec` | 2xxx 效果、7401 写变量、8002 循环、9000–9002 表现 | 必须接在 exec 链上。只连 data 边不接 exec：服务端不执行，Validate 报错 |
| `pure` | 条件、常量、取值、数学、逻辑、选目标、列表、读变量、分支 | 可以接在 exec 链上（false 时拦下下游），也可以**不接 exec、只连 data 边**：用到它的节点执行前按需计算，一次执行只算一次 |

所以数学 / 取值节点不再需要串进 exec 链，直接把输出连到要用的输入即可。

## 4. 端口类型

`number` / `bool` / `string` / `entity`（单个实体）/ `entity_list` / `any`。

- `any` 与任何类型互通；`entity` 可以连到 `entity_list`；其余必须相同。
- `entity` / `entity_list` 输入只能连线，没有可填的静态值。
- `target` / `entity` 这两个输入是枚举（1 / 2 …），不能连实体。要让节点作用于某个实体，连到 **`target_uuid`**
  （常见来源：7300 `first`、8002 `item`、7044 / 触发器的 `caster` / `target` / `event_source`）。
- 效果节点另有输入 `targets`（对列表里每个目标各执行一次）/ `select`（内联选目标规则，JSON）/ `include_dead`，
  输出 `targets` / `target_count` / `hits` / `target_uuid`。
- 连了线的输入本次没收到值（来源没执行 / 被拦下）时，节点不执行并拦下下游；`optional` 端口除外（7203 的 a / b，不限类型）。
- `required` 输入必须连线或填静态值。

节点上的显示：每个节点只有一个 Return 引脚，默认对应默认出口；从它拖到某个输入时，如果默认出口类型不符，
自动换成第一个类型相符的输出（例如 7300 连到 `targets` 输入时用 `targets`）。要换别的输出，选中 data 边后在
右侧 Inspector 的 Out 下拉里选。

## 5. 循环（8002）

- 两个 exec 出口：`body`、`done`。循环体 = 从 body 能走到的所有节点。
- 循环体只能从 `done` 离开：有 exec 边从循环体连到循环外（或反过来），服务端不执行这个循环，Validate 报错。
- 循环体内「目标」= 当前项，所以 `target = 1` 的伤害、读目标属性等不用改就是逐项处理；也可以用 `item` 输出。
- 循环体里的输出连到循环外：拿到的是最后一轮的值，循环 0 次时缺值（Validate 告警）。

## 6. 变量（7400 读 / 7401 写）

- `name`、`scope` 只能填静态值。`scope`：`local`（默认，本次执行）/ `cast`（本次施法，引导各跳共用）/ `unit`（挂在单位上）。
- 7401 必须在 exec 链上；`op` = `set` / `add`；输出 `new_value`，没有主值。
- Validate 只检查 `local`：读了没写、写了没读、某条路径上读之前没写（给 `default` 可消除）。

## 7. Validate 规则

规则与 `graph_compiler.lua` 一致，另把「连了也不会生效」的情况升级为 Error。

| 级别 | 规则 |
|------|------|
| Error | 未知 actionType；节点不在服务端契约里 |
| Error | exec 环（含 body 边）；触发器接了 exec 入边 |
| Error | 效果节点只连 data 边、没接 exec 边 |
| Error | exec 边越过循环体 |
| Error | data 边缺 `in` / `out`；输出或输入端口不存在；连到只能填静态值的参数 |
| Error | 类型不符；实体连到 `target` / `entity`；连到没有主值的节点的 value / result |
| Error | required 输入既没连线也没填值；变量节点没有静态变量名；纯计算节点之间 data 成环 |
| Warning | 不能保证来源先于消费方执行；来源可能被跳过而消费方照常执行 |
| Warning | 循环体内的输出连到循环外 |
| Warning | 同一输入连了多条 data 边（optional 端口除外；分支汇合用 7203） |
| Warning | exec 边的 `port` 无效；`join` 不是 any / all；变量 `scope` 无效 |
| Warning | 效果节点没接任何 exec 边（会作为根节点最先执行）；孤立节点；循环体为空 |
| Warning | local 变量读写顺序问题 |

## 8. 试跑

| 方式 | 说明 |
|------|------|
| **Run**（本地） | 粗略模拟：只算数值 / 逻辑 / 条件和部分效果节点的近似输出，没有战斗房间和实体。实体、列表、选目标、变量、循环不模拟，日志里标 `[skip-sim]` |
| **Export Case**（服务端） | 把当前图导出成服务端技能图用例（Lua）。放进 `service/combat_mgr/graph_cases/`，执行 `lua tools/run_graph_cases.lua graph_cases/<文件> -v`，得到真实的编译告警和逐节点执行记录；补上 `expect` 后可进 CI 回归。格式见服务端 `graph_case.lua` |

## 9. 模块索引

| 模块 | 路径 | 职责 |
|------|------|------|
| 契约 | `Data/NodeContract.cs` | 读 `skill_graph_nodes.json`；端口类型兼容规则 |
| Catalog | `Data/ActionCatalog.cs` | 读 `action_catalog.json`；`ApplyContract` 校正 |
| 输出 | `Data/ActionOutputRegistry.cs` | 节点输出列表、默认出口 |
| 模型 / 序列化 | `Data/SkillGraphModels.cs`、`Data/SkillSerializer.cs` | 图模型、JSON / Excel 落地格式 |
| 校验 | `Data/SkillValidator.cs` | 编译检查 |
| 用例导出 | `Data/SkillCaseExporter.cs` | 导出服务端技能图用例 |
| 本地模拟 | `Data/SkillGraphExecutor.cs`、`Data/SkillNodeSimulator.cs` | Run 按钮 |
| 节点 UI | `GraphView/SkillNodeView.cs` | 引脚、内联编辑、循环的 body / done 出口 |
| 连线 | `GraphView/SkillGraphView.cs`、`GraphView/SkillPortTypes.cs` | 连线兼容判断、自动挑输出 |
