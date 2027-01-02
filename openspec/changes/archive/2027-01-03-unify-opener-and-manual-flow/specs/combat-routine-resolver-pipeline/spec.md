## MODIFIED Requirements

### Requirement: resolver 的结果是封闭的
resolver SHALL 只返回封闭集合 `NoDecision`、`Execute`、`StopLane`、`StopForFrame` 中的一个（v4 移除 `PlanRequest`），SHALL NOT 有第五种取值，也 SHALL NOT 携带延迟的工作。`NoDecision` SHALL 只表示"本 resolver 这一次不决策、继续交给同队列后续的 resolver"；返回值里没有、也 SHALL NOT 新增任何由作者填写的诊断理由字段，宿主诊断只按 resolver 的诊断键记录非 `NoDecision` 的结果。`StopLane` SHALL 只停掉当前 lane；`StopForFrame` SHALL 停掉本帧后续的 resolver；`Execute` SHALL 选出由 catalog 支持、带显式目标与窗口偏好的意图，并停掉本帧后续的 resolver。每一帧 SHALL 最多开始一次游戏动作提交，优先请求、`OpenerRuntime` 与 resolver SHALL 汇入同一个 scheduler submission gate。

#### Scenario: GCD resolver 返回 `StopLane`
- **WHEN** 当前 GCD resolver 返回 `StopLane`
- **THEN** 后续 GCD resolver 不再运行，但符合条件的 oGCD lane 仍可运行

#### Scenario: 诗人故意保留一次 proc
- **WHEN** 爆发策略要求保留一个可用的 proc，且此时不应选择任何动作
- **THEN** resolver 返回 `NoDecision` 且不产生任何提交；保留的原因 SHALL NOT 经返回值表达（返回值里没有理由字段），作者要说明只能写在自己的代码或日志里

#### Scenario: 触发规则请求 plan 接管
- **WHEN** v4 契约下包声明起手编排
- **THEN** `ResolverOutcome` 不再包含 `PlanRequest`（封闭为四值），起手统一经 `Rotation.Openers(...)` 声明并由宿主 `OpenerRuntime` 接管，而非由 resolver 动态请求 plan

### Requirement: 既有普通 Resolver 可附加有界候选能力
声明 v4 契约的包 MAY 给已有普通 Gcd 或 Ogcd 注册键附加一次纯候选回调和一次受理通知。宿主 SHALL 在冻结前验证原 handler 仍存在，附加键唯一、回调齐全且 lane 正确。按原有声明顺序访问该键时 SHALL 只调用原 handler 或候选构建者之一，不新增第五种 Resolver 结果、不比较不同 Resolver 的候选，也不得跨越已有停止边界。当 `CombatOpeningModule` 因环境阻断按 `YieldToCandidateResolver` 让渡当前帧时，宿主 SHALL 启用该帧的 `WithCandidates` 与 `WithOutlook` 路径，使常规候选安全接管当帧决策。

#### Scenario: 原键不可用
- **WHEN** 附加声明指向不存在的键、重复键、空委托或非普通 Gcd/Ogcd 声明
- **THEN** 原子拒绝候选发布，不产生可部分调用的注册

#### Scenario: 有候选和没有候选的区别
- **WHEN** 候选能力启用，候选构建者没有给出动作
- **THEN** 按 `NoDecision` 继续，不再调用该键的原 handler；若给出非空合法列表而所有项均被环境预检排除，本帧结束新动作选择

#### Scenario: 内容非法或运行中抛错
- **WHEN** 候选列表超容量、局部 ID 重复、目录键无效或跨 lane
- **THEN** 拒绝整批并记录，不执行部分结果；构建中抛异常时丢弃已写部分，按原回调异常和设置故障规则处理

#### Scenario: 起手让渡帧启用候选路径
- **WHEN** `CombatOpeningModule` 当前步被机制阻断并按 `YieldToCandidateResolver` 让渡单帧
- **THEN** 宿主在该帧放行带 `WithCandidates` 与 `WithOutlook` 的常规 Resolver 选出安全瞬发动作

#### Scenario: 旧停止语义仍有效
- **WHEN** 先前的 resolver 已返回 `StopLane` 或 `StopForFrame`
- **THEN** 属于被停止范围的候选回调不执行，也不通过附加能力重启扫描
