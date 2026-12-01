# Spine 事件驱动的 AttackAll 特效改造方案

> 目标：用 U 键测试 `AttackAll` 动画驱动的三段式特效。
>
> - 按下 U：播放 `AttackAll`，同时在根节点播放拖尾 01。
> - 动画到 0.233s：触发 `VFX_ReleaseStart`，播放蓄力 01，并播放 `vfx_warrior_spike_multi_01`。
> - 动画到 0.766s：触发 `VFX_ReleaseEnd`，播放闪光 01。
> - 重复按 U：只有当前施法已经到达 `VFX_ReleaseStart` 后，才允许打断并开始下一次施法；被中断的旧施法不再播放闪光 01。
> - 不做手部跟随。所有特效统一在根节点生成，再按各自的 Offset 摆到正确位置。
>
> 本文只给分析和修改方案，不修改现有脚本、预制体或场景。
>
> **实施更新（最新）**：实际脚本 `EffectPlayTester.cs` 已改为直接使用三个拆分预制体内部的局部位置，不再提供 Offset。拖尾/蓄力/闪光在 `castSpawnPoint` 生成，尖刺在 `hitSpawnPoint` 生成；预制体内部的位置就是最终位置。本文第 5 节和第 6.5 节的 Offset 说明为早期方案，仅供参考。

---

## 0. 结论摘要

1. **目标动画是 `AttackAll`，不是 `Cast`**。两个事件都加在 `AttackAll` 上，时间分别是 0.233s 和 0.766s。
2. **只使用两个事件名**：
   - `VFX_ReleaseStart`：技能真正开始释放的节点。
   - `VFX_ReleaseEnd`：技能释放完毕的节点。
3. **不使用手部骨骼跟随**。所有特效统一从根节点生成，再用 `trailOffset` / `chargeOffset` / `flashOffset` / `spikeOffset` 摆到正确位置。这样不需要 `BoneFollower`，也不需要处理“事件回调时骨骼世界变换还没更新”的时序问题。
4. **方向正确**：用 Spine 事件替代 ParticleSystem 的 StartDelay 是合适的。事件跟随动画时间轴；停止旧轨道后，旧的 `VFX_ReleaseEnd` 不会触发，正好满足“被打断就不播放闪光”的要求。
5. **最容易踩的坑**：
   - 蓄力 01 和闪光 01 的**所有子粒子系统**都带有 0.233/0.766 的 StartDelay，不能只清根节点。
   - 原预制体根节点是 **5 倍缩放**，当前测试脚本又把实例 `localScale` 覆盖成 1；拆分后要沿用同一套缩放约定，否则大小会差 5 倍。
   - 拖尾的动画曲线绑定路径是 `拖尾01`，拆分时要保留这个子节点名和根节点上的 Animator，否则动画不会生效。
   - `AttackAll` 在 0.833s 已经有一个旧的 `Trigger`。新方案不要使用 `Trigger`，并且测试 U 时要避免旧 `EffectPlayTester` 的 P 键监听同时生效。
   - 拆分段根节点后，原预制体里 `蓄力01`、`闪光01` 的局部位置要转移到脚本的 Offset 里，否则位置会变。

---

## 1. 当前资产事实（分析依据）

### 1.1 `vfx_warrior_cast_aoe_01.prefab`

层级和组件：

```text
vfx_warrior_cast_aoe_01 (根节点, scale = 5, Animator)
├─ 拖尾01 (TrailRenderer)
├─ 蓄力01 (ParticleSystem, startDelay = 0.233, localPosition ≈ (1.19, 2.45))
│  ├─ 条带 (ParticleSystem, startDelay = 0.233)
│  ├─ 粒子_亮 (ParticleSystem, active = false, startDelay = 0.233)
│  ├─ 粒子_暗 (ParticleSystem, active = false, startDelay = 0.233)
│  ├─ 血块 (ParticleSystem, active = false, startDelay = 0.233)
│  ├─ 外环1 (ParticleSystem, startDelay = 0.233)
│  ├─ 内环1 (ParticleSystem, startDelay = 0.233)
│  └─ 光晕 (ParticleSystem, startDelay = 0.233)
└─ 闪光01 (ParticleSystem, startDelay = 0.766, localPosition ≈ (0.453, 2.703))
   ├─ 外圈1 (ParticleSystem, startDelay = 0.766)
   ├─ 光 (ParticleSystem, startDelay = 0.766)
   ├─ 烟雾_亮 (ParticleSystem, startDelay = 0.766)
   ├─ 烟雾_暗 (ParticleSystem, startDelay = 0.766)
   ├─ 粒子_亮 (ParticleSystem, startDelay = 0.766)
   └─ 粒子_暗 (ParticleSystem, startDelay = 0.766)
```

关键事实：

- 根节点 `m_LocalScale = (5, 5, 5)`。
- 根节点上的 Animator 使用 `vfx_warrior_cast_aoe_01.controller`，其中只有一个状态，clip 是 `vfx_warrior_cast_aoe_01.anim`。
- 该 clip **只动画 `拖尾01` 的局部位置和局部缩放**，没有动画蓄力 01/闪光 01 的 StartDelay。
- 拖尾 clip 的局部位置第一帧约为 `(-0.412, 1.034)`，之后沿作者曲线移动到约 `(1.069, 2.385)`；这是原构图的一部分。
- 蓄力 01 的 8 个 ParticleSystem、闪光 01 的 7 个 ParticleSystem，StartDelay 全部与各自根节点相同（0.233 或 0.766），都是“绝对延迟”。
- 拖尾 01 的 TrailRenderer：`time = 0.2`、`minVertexDistance = 0.1`、`autodestruct = false`、`emitting = true`。
- 各粒子系统的序列化字段显示 `moveWithTransform: 0`，通常对应 World 模拟空间。新方案不跟随根节点，因此这个设置可以保留。
- 预制体使用了 SortingLayerID `1841003146`，不同子物体的 SortingOrder 为 0 或 1。

### 1.2 Spine 资源

`Assets/TestSpine/Role/role.json`：

- Spine 版本：4.3.26。
- 已有事件定义：`HitReceived`、`Trigger`。
- 动画：
  - `AttackAll`：时长约 1.333s，现有事件 `VFX_ReleaseStart@0.2333`、`VFX_ReleaseEnd@0.7667`、`Trigger@0.8333`。前两个已直接写入 `role.json`。
  - `AttackSP`：时长约 3.333s，有一个 `Trigger` 在 2.0s。
  - `Cast`：时长约 1.0s，没有事件。**本方案不使用 `Cast`**。
- `AttackAll` 的 `Trigger` 是旧 `EffectPlayTester` 的 P 键测试用的；新方案的两个事件不要复用它。
- 场景 `Assets/Scenes/MainTest.unity` 当前的 `EffectPlayTester` 配置：
  - `_castSpineAnimation: AttackAll`
  - `_hitSpineAnimation: AttackAll`
  - `_triggerEventName: Trigger`
  - `castEffect` 指向 `vfx_warrior_cast_aoe_01`
  - `hitEffect` 指向 `vfx_warrior_spike_multi_01`
  - 按键：I = Cast，O = Hit，P = 播放 AttackAll 并等待 Trigger。

### 1.3 `vfx_warrior_spike_multi_01.prefab`

- 根节点 scale = 1。
- 共 8 个 ParticleSystem，StartDelay 全部为 0。
- 所有粒子系统 `playOnAwake = 1`，`looping = 0`。
- 它当前就是场景里的 `hitEffect`。

---

## 2. 方案说明

### 2.1 为什么事件驱动是对的

当前的 StartDelay 方案有三个问题：

1. **不可单独取消**：闪光 01 的延迟写在 ParticleSystem 里，一旦特效实例生成，0.766s 后的闪光一定会播；即使动画被中断，它也会出现。
2. **和动画时间轴脱节**：如果 Spine 动画变速、换动画、缩短前摇，StartDelay 不会自动跟着变。
3. **难以表达“到达某个动作节点”**：0.233/0.766 只是时间数字，不是动画语义；改动作后需要重新对时间。

Spine 事件方案的优点：

- 事件定义在动画时间轴上，动画变速时事件跟着变速。
- 事件只在动画播放到该时间点时触发；停止/清空轨道后，后续事件不会触发。
- 事件是“语义节点”，例如“释放开始”“释放结束”，比裸时间更稳定。
- 只需一个监听器，按事件名分发，不需要为每段特效写协程。

结论：**用 Spine 事件替代 StartDelay 是正确的，建议保留这个方向。**

### 2.2 本方案的具体选择

- 动画：`AttackAll`。
- 事件：`VFX_ReleaseStart`（0.233s）、`VFX_ReleaseEnd`（0.766s）。
- 特效：拆成拖尾、蓄力、闪光三个预制体；尖刺沿用现有 `vfx_warrior_spike_multi_01`。
- 生成位置：统一从根节点生成，再按各自的 Offset 摆放。
- 跟随：不做手部跟随，不做 `BoneFollower`，不读取骨骼。
- 打断：只在 `VFX_ReleaseStart` 之后允许打断；被打断的旧施法不会收到 `VFX_ReleaseEnd`，所以旧闪光不会播放。

### 2.3 为什么“被打断就不播放闪光”能自然成立

因为闪光不是用 StartDelay 或 `Invoke` 预约的，而是**只在 `VFX_ReleaseEnd` 事件触发时生成**。

- 在 0.233s ~ 0.766s 之间打断：`ClearTracks()` 后旧动画不再推进，`VFX_ReleaseEnd` 不会触发，旧闪光不会生成。
- 在 0.766s 之后打断：闪光已经生成，属于“已经释放”，可以继续播完。
- 如果使用 StartDelay：即使动画被中断，已经生成的闪光 01 仍会在 0.766s 后自己播放，无法取消。这正是要改成事件驱动的原因。

---

## 3. 事件命名与添加

### 3.1 最终事件名

| 事件名 | 含义 | 对应时间 |
|---|---|---:|
| `VFX_ReleaseStart` | 技能真正开始释放的节点 | `AttackAll` 0.233s |
| `VFX_ReleaseEnd` | 技能释放完毕的节点 | `AttackAll` 0.766s |

命名理由：

- `VFX_` 前缀把特效事件和玩法事件分开；现有 `HitReceived`、`Trigger` 不会混淆。
- `ReleaseStart` / `ReleaseEnd` 直接对应该动作的“开始释放 / 释放完毕”，不绑定蓄力、闪光或具体动画名（例如 `Cast`）。
- 以后别的动画也可以复用这两个事件名，在 Unity 里配置不同的特效和 Offset。
- 只使用这两个事件，不再增加额外的事件名。

### 3.2 在 Spine 里加事件

当前 `role.json` 已经直接写入这两个事件；下面的 Spine 编辑器步骤用于以后从 Spine 工程重新导出时保持一致。

推荐用 Spine 编辑器：

1. 打开角色工程，在 Events 视图新增 `VFX_ReleaseStart`、`VFX_ReleaseEnd`。
2. 打开 `AttackAll` 动画。
3. 在动画时间轴 0.233s 和 0.766s 处插入事件关键帧，分别选择两个事件。
4. 保留原来的 `Trigger` 事件，不要删除；旧 `EffectPlayTester` 还在用它。
5. 导出 JSON（或二进制），Unity 会重新导入 `role_SkeletonData.asset`。
6. 在 Unity 里选中 `role_SkeletonData.asset`，确认 Events 列表里有这两个事件。

如果暂时没有 Spine 编辑器，只能临时改 `role.json`：

- 在根级 `events` 里增加：

```json
"events": {
  "HitReceived": {},
  "Trigger": {},
  "VFX_ReleaseStart": {},
  "VFX_ReleaseEnd": {}
}
```

- 在 `animations.AttackAll` 的 `events` 数组里增加两个事件（保留原来的 `Trigger`）：

```json
"events": [
  { "time": 0.23333333, "name": "VFX_ReleaseStart" },
  { "time": 0.76666665, "name": "VFX_ReleaseEnd" },
  { "time": 0.8333333, "name": "Trigger" }
]
```

注意：

- `role.json` 是导出的源文件，手改之后如果美术再次从 Spine 导出会被覆盖。手改只适合临时测试。
- 事件时间是动画时间轴上的秒数，不受 `SkeletonAnimation.timeScale` 影响；动画变速时事件会跟着缩放。
- 0.2333/0.7667 对应 60fps 的第 14/46 帧；用 0.233/0.766 也可以，差别只在帧对齐。
- 不要动 `AttackAll` 原来的 `Trigger`，除非你同时修改旧 `EffectPlayTester`。

### 3.3 和旧 `Trigger` 的关系

`AttackAll` 在 0.833s 有一个旧的 `Trigger`。新方案的两个事件不使用它，但测试时要注意：

- 旧 `EffectPlayTester` 只有在按下 P 键时才会订阅 `AnimationState.Event`，监听 `Trigger`。
- 如果你在 U 施法期间没有按过 P，旧监听器通常不会生效。
- 但如果你先按了 P，或者旧监听器还在等待，`AttackAll` 播放到 0.833s 时可能触发旧的 Hit 特效（尖刺），造成重复/多余的效果。
- 测试 U 时，建议暂时禁用旧 `EffectPlayTester` 组件，或者至少不要按 I/P。
- 注意：旧脚本没有在 `OnDisable` 里退订 `AnimationState.Event`。如果你之前按过 P，旧脚本可能仍持有 `Trigger` 订阅；单纯禁用组件不会自动退订。最稳妥的做法是重新加载场景/重新进入 Play 模式，或者临时移除旧脚本组件，确保没有待触发的 P 订阅。
- 长期方案：把旧的 Hit 测试换成 `AttackSP`，或者把旧测试脚本从正式流程里移除。

### 3.4 事件与效果映射

| 时间 | 事件 | 状态变化 | 播放内容 |
|---:|---|---|---|
| 0.233s | `VFX_ReleaseStart` | Windup → Releasing | 蓄力 01 + `vfx_warrior_spike_multi_01` |
| 0.766s | `VFX_ReleaseEnd` | Releasing → Finishing | 闪光 01 |
| 0.833s | `Trigger` | 新脚本忽略 | 旧测试脚本可能生成 Hit；测试 U 时避免 |

---

## 4. 完整流程

### 4.1 状态定义

```text
Idle
  └─ 按 U → Windup

Windup（0 ~ 0.233s，不可打断）
  ├─ 收到 VFX_ReleaseStart → Releasing
  └─ 按 U → 忽略

Releasing（0.233s ~ 0.766s，可打断）
  ├─ 收到 VFX_ReleaseEnd → Finishing
  └─ 按 U → 中断旧施法 → 重新 BeginCast

Finishing（0.766s ~ 动画结束，可打断）
  ├─ 动画结束 → Idle
  └─ 按 U → 中断旧施法 → 重新 BeginCast

Idle
  └─ 等待下一次 U
```

### 4.2 逐步流程

| 步骤 | 时间/条件 | 状态 | 行为 | 生成的实例 |
|---|---|---|---|---|
| 1 | 按下 U，当前 Idle | Idle → Windup | 清空旧轨道；播放 `AttackAll`；在根节点生成拖尾 | Trail |
| 2 | `AttackAll` 播放到 0.233s，收到 `VFX_ReleaseStart` | Windup → Releasing | 在根节点 + `chargeOffset` 生成蓄力；在根节点 + `spikeOffset` 生成尖刺 | Charge、Spike |
| 3 | `AttackAll` 播放到 0.766s，收到 `VFX_ReleaseEnd` | Releasing → Finishing | 在根节点 + `flashOffset` 生成闪光 | Flash |
| 4 | `AttackAll` 播放结束 | Finishing → Idle | 清理引用；允许下一次 U | 无 |
| 5 | Windup 阶段按 U | Windup | 忽略，不打断 | 无 |
| 6 | Releasing/Finishing 阶段按 U | Releasing/Finishing | `ClearTracks()` 停止旧施法；销毁旧拖尾/蓄力；重新执行步骤 1 | 新 Trail |

### 4.3 打断时哪些东西要清

| 对象 | 打断时处理 | 理由 |
|---|---|---|
| 旧 Spine 轨道 | `ClearTracks()` | 旧 `VFX_ReleaseEnd` 不会再触发 |
| 旧拖尾 | 销毁 | 属于旧施法，避免重叠 |
| 旧蓄力 | 销毁 | 属于旧施法，避免两个蓄力叠在一起 |
| 旧尖刺 | 可保留，让它播完 | 已经释放的地面效果；如果不想保留可以一起销毁 |
| 旧闪光 | 如果还没触发：不会生成；如果已经触发：可保留播完 | 闪光是一次性释放，已经出现就让它结束 |

### 4.4 一帧内的输入顺序

- U 键在 `Update` 里处理，Spine 动画和事件在 `LateUpdate` 更新。
- 如果在 `VFX_ReleaseStart` 的同一帧按下 U，输入可能先于事件执行，从而被当成 Windup 忽略；下一帧状态才变成 Releasing。最多一帧的差异，测试时可以接受。
- 如果要求帧级精确，可以在输入处理时读取 `currentTrack.TrackTime` 和事件时间做比较；但这样会把事件时间又写回代码，不推荐。

---

## 5. 根节点与 Offset

### 5.1 `spawnRoot` 用哪个 Transform

推荐使用**原特效的生成原点**，也就是旧 `EffectPlayTester` 里的 `castSpawnPoint`（或一个与它重合的 `VfxRoot`）。

原因：

- 原预制体的内部布局（`蓄力01` 在 (1.19, 2.45)、`闪光01` 在 (0.453, 2.703)）都是相对于这个原点。
- 用同一个原点，拆分后的 Offset 可以直接沿用这些原始局部坐标，视觉最容易还原。
- 当前场景的 `castSpawnPoint` 是 Hero 的子物体，`localPosition = (0,0)`，所以它和 Hero 根节点的世界位置重合；用 `spawnRoot = Hero 根节点` 也能得到同一个原点，不需要额外加 `(-4.7, -1)`。`(-4.7, -1)` 是 Hero 根节点自身的世界坐标，不是两者之间的偏移。
- 如果以后美术移动了 `castSpawnPoint`，再直接用它作为 `spawnRoot`，或者把它的局部偏移合并进各个 Offset。

如果只是想要一个简单的测试根节点，也可以：

- `spawnRoot = castSpawnPoint`（推荐，语义明确）；
- `spawnRoot = Hero 根节点`（当前场景与 `castSpawnPoint` 重合）；
- 或者新建一个空物体 `VfxRoot`，放在角色脚下/中心，`spawnRoot = VfxRoot`。

### 5.2 默认 Offset

拆分时建议把每个分段的根节点局部位置清零，然后把原局部位置写进脚本的 Offset：

| 参数 | 默认值 | 来源 |
|---|---|---|
| `trailOffset` | `(0, 0, 0)` | 拖尾的局部位置由它自己的 clip 动画控制，第一帧约 (-0.412, 1.034) |
| `chargeOffset` | `(1.19, 2.45, 0)` | 原 `蓄力01` 的局部位置 |
| `flashOffset` | `(0.453, 2.703, 0)` | 原 `闪光01` 的局部位置 |
| `spikeOffset` | 先用 `(1.19, 2.45, 0)` | 与蓄力同点；如果尖刺要落在地面，再调 Y |

注意：旧的 `hitSpawnPoint` 在 Hero 本地约为 `(44.5, -1)`，和 `castSpawnPoint` 不是同一个点。如果尖刺要沿用旧的命中位置，需要单独计算 `spikeOffset`，不要直接套用 `chargeOffset`。

这样拆分后的预制体都以自己的中心为原点，位置完全由脚本的 Offset 控制，后续调位置不需要改预制体。

如果不想清分段根节点的局部位置，也可以保留原局部位置，然后把对应 Offset 设为 0；但不要两边都保留，否则位置会叠加两次。

### 5.3 Offset 的坐标空间和缩放

推荐生成位置的公式：

```csharp
Vector3 worldPosition = spawnRoot.position + spawnRoot.rotation * offset;
GameObject instance = Instantiate(prefab, worldPosition, spawnRoot.rotation);
instance.transform.localScale = spawnScale; // 默认 1，覆盖预制体根节点的 5 倍缩放
```

说明：

- `offset` 按 `spawnRoot` 的朝向旋转，但不乘 `spawnRoot` 的 `lossyScale`。
- 这一点很重要：当前场景 Hero 根节点的 scale 是 0.2；如果直接用 `spawnRoot.TransformPoint(offset)`，Offset 会被缩小到 0.2 倍，和原预制体的构图不一致。
- 旧测试脚本是把特效作为顶层物体生成，再设置 `localScale = 1`，所以特效内部坐标不受 Hero 的 0.2 缩放影响。上面的公式保持同样的行为。
- 如果你把 `spawnRoot` 做成一个 scale = 1 的顶层 `VfxRoot`，那么 `spawnRoot.TransformPoint(offset)` 和上面的公式等价。

### 5.4 缩放约定

- 原预制体根节点 scale = 5。
- 旧测试脚本把实例 `localScale` 设为 1，所以场景里看到的是原预制体的 1/5 大小。
- 新脚本默认 `spawnScale = (1,1,1)`，沿用这个约定；Offset 也按这个 1 倍空间填写。
- 如果要按预制体原始 5 倍播放，把 `spawnScale` 改成 `(5,5,5)`，同时把所有 Offset 乘以 5；否则位置会对不上。
- 对测试来说，建议先用 `spawnScale = 1`，和旧效果对照。

### 5.5 旋转和排序

- 生成时使用 `spawnRoot.rotation`，让特效随角色朝向旋转。
- 如果角色会左右翻转（负 scale），Offset 的 X 符号可能需要额外处理；测试阶段先按当前朝向调好。
- 特效作为顶层物体生成，不挂到 Hero 的 SortingGroup 下，保持原预制体的 SortingLayer/Order。
- 如果发现特效被角色挡住，检查 ParticleSystemRenderer 的 SortingLayerID 和 SortingOrder，而不是改 Z。

### 5.6 明确不做手部跟随

本方案不做以下事情：

- 不读取 `handR1a` / `handL1a` / `VfxPoint` 骨骼。
- 不使用 `BoneFollower` 或 `SkeletonUtilityBone`。
- 不使用 `OnMeshAndMaterialsUpdated` 延迟生成。
- 不把手部运动实时映射到特效上。

效果会在生成时固定在世界位置；如果角色在施法过程中移动，特效不会跟着手走。这是当前选择的简化方案，和原预制体的固定构图一致。

如果以后确实需要手部跟随，再单独加锚点即可；不要在本次改造里混入手骨逻辑。

---

## 6. 修改方案

### 6.1 拆分预制体

建议先备份原预制体，再复制出三个：

| 新预制体 | 保留 | 删除 | 组件处理 | StartDelay | Play On Awake |
|---|---|---|---|---|---|
| `vfx_warrior_cast_trail_01.prefab` | 根节点 + `拖尾01` | `蓄力01`、`闪光01` | 保留根节点 Animator/Controller/clip | 无粒子 | TrailRenderer 保持 Emitting |
| `vfx_warrior_cast_charge_01.prefab` | 根节点 + `蓄力01` | `拖尾01`、`闪光01` | 删除根节点 Animator | 8 个系统全部改为 0 | 全部取消 |
| `vfx_warrior_cast_flash_01.prefab` | 根节点 + `闪光01` | `拖尾01`、`蓄力01` | 删除根节点 Animator | 7 个系统全部改为 0 | 全部取消 |
| `vfx_warrior_spike_multi_01.prefab` | 保持现状 | 无 | 保持 | 已经是 0 | 建议改为取消 |

具体步骤：

1. 复制 `vfx_warrior_cast_aoe_01.prefab` 三次，分别命名。
2. **拖尾预制体**：
   - 只保留根节点和 `拖尾01`。
   - 保留根节点上的 Animator；clip 的绑定路径是 `拖尾01`，所以不要改这个子节点名，也不要把 `拖尾01` 提升成根节点。
   - 根节点 scale 保持 5；生成时如果要沿用当前测试的视觉大小，仍然把实例 `localScale` 设为 1（相当于整体缩小到 1/5）；如果要按原始 5 倍播放，设为 5。
   - `trailOffset` 用 0；拖尾的位置由它自己的 clip 控制。
3. **蓄力预制体**：
   - 只保留根节点和 `蓄力01`。
   - 删除根节点 Animator，避免它去找不存在的 `拖尾01`。
   - 把 `蓄力01` 及其 7 个子 ParticleSystem 的 Start Delay 全部改为 0。
   - 所有 ParticleSystem 的 Play On Awake 改为 false。
   - `蓄力01` 的局部位置改为 (0,0,0)，让预制体以“蓄力中心”为原点；原来的 (1.19, 2.45) 写进脚本的 `chargeOffset`。
   - 保留 `粒子_亮`、`粒子_暗`、`血块` 原来的 active 状态（当前是关闭的）；如果想让它们参与，在预制体里手动打开，脚本不会自动激活未激活的 GameObject。
4. **闪光预制体**：
   - 只保留根节点和 `闪光01`。
   - 删除根节点 Animator。
   - 把 `闪光01` 及其 6 个子 ParticleSystem 的 Start Delay 全部改为 0。
   - 所有 ParticleSystem 的 Play On Awake 改为 false。
   - `闪光01` 的局部位置改为 (0,0,0)，原来的 (0.453, 2.703) 写进脚本的 `flashOffset`。
5. **尖刺预制体**：
   - StartDelay 已经是 0，不需要改。
   - 建议把 8 个 ParticleSystem 的 Play On Awake 改为 false，由脚本显式 Play，避免实例化瞬间自动播放。
   - 根节点 scale 保持 1。
   - 生成位置用 `spikeOffset`，默认先用蓄力位置，或者按地面效果调 Y。

### 6.2 为什么必须清所有子粒子的 StartDelay

蓄力 01 的 8 个系统、闪光 01 的 7 个系统，各自的 StartDelay 都是 0.233/0.766。如果在 Unity Inspector 里只清根节点：

- 根节点会在事件时立刻 Play；
- 子节点仍然会在各自 Play 后延迟 0.233/0.766，导致视觉比事件晚一整个延迟；
- 因为脚本会 `Play(true)` 播放所有子节点，子节点会各自再延迟一次。

所以必须在预制体里逐个检查 Main 模块的 Start Delay，把所有子系统的值都改成 0。改完后可以在 Inspector 里搜索 `Start Delay`，或者逐个展开确认。

### 6.3 在 `AttackAll` 上加事件

按第 3.2 节操作。建议：

- 新增 `VFX_ReleaseStart` @ 0.2333s；
- 新增 `VFX_ReleaseEnd` @ 0.7667s；
- 保留原来的 `Trigger` @ 0.8333s，不要删除。

验证：

- 在 Unity 里选中 `role_SkeletonData.asset`，确认 Events 列表有这两个事件。
- 选中 Hero 的 SkeletonAnimation，确认 `AttackAll` 可以正常播放。
- 在脚本的 `[SpineEvent]` 下拉里能看到新事件。

### 6.4 场景配置

1. 暂时禁用旧的 `EffectPlayTester` 组件，避免 I/P 和新 U 争抢 0 号轨道，也避免旧 `Trigger` 监听在 0.833s 生成多余的 Hit。
   - 如果之前按过 P，旧脚本可能仍持有 `Trigger` 订阅；禁用组件不会自动退订。请重新加载场景/重新进入 Play 模式，或临时移除旧脚本组件。
2. 在 Hero 上或一个空物体上添加新脚本 `SpineAttackVfxTester`。
3. 新脚本字段：
   - `heroAnimation`：Hero 上的 `SkeletonAnimation`。
   - `attackAnimation`：`AttackAll`。
   - `releaseStartEventName`：`VFX_ReleaseStart`。
   - `releaseEndEventName`：`VFX_ReleaseEnd`。
   - `spawnRoot`：建议用原来的 `castSpawnPoint`，或一个与它重合的 `VfxRoot`。
   - `trailEffect` / `chargeEffect` / `flashEffect` / `spikeEffect`：四个预制体。
   - `trailOffset` / `chargeOffset` / `flashOffset` / `spikeOffset`：默认值见第 5.2 节。
   - `spawnScale`：默认 `(1,1,1)`，沿用旧测试的缩放约定。
   - `castKey`：`U`。
4. 旧的 `castSpawnPoint` / `hitSpawnPoint` 可以继续留在场景里；新脚本把 `spawnRoot` 指向 `castSpawnPoint` 即可。

### 6.5 脚本编写说明

建议新建 `Assets/Scripts/SpineAttackVfxTester.cs`，不要直接改 `EffectPlayTester.cs`：

- 旧脚本继续负责 I/O/P 的回归测试；
- 新脚本专注 U 键的 AttackAll 事件驱动施法；
- 测试 U 时先禁用旧脚本，两者不要同时跑。

#### 6.5.1 字段设计

| 字段 | 作用 |
|---|---|
| `heroAnimation` | 施法角色的 SkeletonAnimation |
| `attackAnimation` | 施法动画名，默认 `AttackAll` |
| `releaseStartEventName` / `releaseEndEventName` | 事件名，默认 `VFX_ReleaseStart` / `VFX_ReleaseEnd` |
| `spawnRoot` | 特效生成原点，建议用旧 `castSpawnPoint` |
| `trailEffect` / `chargeEffect` / `flashEffect` / `spikeEffect` | 四段特效预制体 |
| `trailOffset` / `chargeOffset` / `flashOffset` / `spikeOffset` | 生成位置偏移 |
| `spawnScale` | 实例缩放；默认 1，沿用旧测试的 1/5 缩放 |
| `trailLife` / `chargeLife` / `flashLife` / `spikeLife` | 各自的生命周期 |

#### 6.5.2 方法流程

```text
OnEnable / Start
  └─ 订阅 AnimationState.Event

Update
  ├─ 检测 U
  └─ 检测外部轨道变化（防止旧脚本或其他系统换掉轨道）

TryCast
  ├─ Windup：忽略
  └─ 其他：取消旧施法 → BeginCast

BeginCast
  ├─ 状态 = Windup
  ├─ 在 spawnRoot + trailOffset 生成拖尾
  └─ ClearTracks + SetAnimation(0, AttackAll, false)，记录 TrackEntry

OnSpineEvent
  ├─ 过滤 TrackEntry（必须是当前施法的 TrackEntry）
  ├─ 阶段不匹配 → 忽略（防止重复生成）
  ├─ VFX_ReleaseStart → 状态 = Releasing，生成蓄力 + 尖刺
  └─ VFX_ReleaseEnd  → 状态 = Finishing，生成闪光

CancelCurrentCast
  ├─ ClearTracks
  ├─ 销毁旧拖尾/蓄力
  └─ 状态 = Idle

OnDisable
  ├─ 取消订阅
  └─ 清理实例
```

#### 6.5.3 参考实现

以下代码是方案说明，不是对现有脚本的修改。可以直接新建为 `SpineAttackVfxTester.cs`，再按项目风格调整。

```csharp
using Spine;
using Spine.Unity;
using UnityEngine;

/// <summary>
/// U 键测试：Spine 事件驱动的 AttackAll 特效。
/// 拖尾在按下 U 时生成；蓄力/闪光由 VFX_ReleaseStart/VFX_ReleaseEnd 事件触发。
/// 所有特效统一在 spawnRoot + Offset 生成，不做手部跟随。
/// </summary>
public class SpineAttackVfxTester : MonoBehaviour
{
    private enum AttackPhase
    {
        Idle,
        Windup,
        Releasing,
        Finishing
    }

    [Header("Spine")]
    [Tooltip("留空则自动获取本物体上的 SkeletonAnimation")]
    [SerializeField] private SkeletonAnimation heroAnimation;

    [SpineAnimation(dataField: "heroAnimation")]
    [SerializeField] private string attackAnimation = "AttackAll";

    [SpineEvent(dataField: "heroAnimation")]
    [SerializeField] private string releaseStartEventName = "VFX_ReleaseStart";

    [SpineEvent(dataField: "heroAnimation")]
    [SerializeField] private string releaseEndEventName = "VFX_ReleaseEnd";

    [Header("根节点与特效")]
    [Tooltip("建议用原来的 castSpawnPoint，或一个与它重合的 VfxRoot")]
    [SerializeField] private Transform spawnRoot;

    [SerializeField] private GameObject trailEffect;
    [SerializeField] private GameObject chargeEffect;
    [SerializeField] private GameObject flashEffect;
    [SerializeField] private GameObject spikeEffect;

    [Header("偏移（相对 spawnRoot 的局部坐标）")]
    [SerializeField] private Vector3 trailOffset;
    [SerializeField] private Vector3 chargeOffset = new Vector3(1.19f, 2.45f, 0f);
    [SerializeField] private Vector3 flashOffset = new Vector3(0.453f, 2.703f, 0f);
    [SerializeField] private Vector3 spikeOffset = new Vector3(1.19f, 2.45f, 0f);

    [Header("缩放")]
    [Tooltip("默认 1：沿用旧测试 castScale=1 的约定，会覆盖预制体根节点 5 倍缩放")]
    [SerializeField] private Vector3 spawnScale = Vector3.one;

    [Header("生命周期")]
    [SerializeField] private float trailLife = 1f;
    [SerializeField] private float chargeLife = 5f;
    [SerializeField] private float flashLife = 5f;
    [SerializeField] private float spikeLife = 5f;

    [Header("按键")]
    [SerializeField] private KeyCode castKey = KeyCode.U;

    private AttackPhase phase;
    private TrackEntry currentTrack;
    private bool subscribed;

    private GameObject trailInstance;
    private GameObject chargeInstance;

    private void Awake()
    {
        if (heroAnimation == null)
            heroAnimation = GetComponent<SkeletonAnimation>();

        if (spawnRoot == null)
            spawnRoot = transform;
    }

    private void OnEnable()
    {
        Subscribe();
    }

    private void Start()
    {
        // SkeletonAnimation 的 Awake 先完成，这里再订阅更稳妥
        Subscribe();
    }

    private void Subscribe()
    {
        if (subscribed || heroAnimation == null || heroAnimation.AnimationState == null)
            return;

        heroAnimation.AnimationState.Event += OnSpineEvent;
        subscribed = true;
    }

    private void OnDisable()
    {
        if (subscribed && heroAnimation != null)
        {
            heroAnimation.AnimationState.Event -= OnSpineEvent;
            subscribed = false;
        }

        CancelCurrentCast();
        DestroyInstance(ref trailInstance);
        DestroyInstance(ref chargeInstance);
        phase = AttackPhase.Idle;
    }

    private void Update()
    {
        if (Input.GetKeyDown(castKey))
            TryCast();

        GuardExternalTrackChange();
    }

    private void TryCast()
    {
        // ReleaseStart 之前不可打断
        if (phase == AttackPhase.Windup)
            return;

        CancelCurrentCast();
        BeginCast();
    }

    private void BeginCast()
    {
        if (heroAnimation == null || heroAnimation.AnimationState == null)
            return;

        if (string.IsNullOrEmpty(attackAnimation))
        {
            Debug.LogWarning("[SpineAttackVfxTester] 未配置施法动画。", this);
            return;
        }

        phase = AttackPhase.Windup;
        currentTrack = null;

        // 拖尾在按下 U 时生成
        trailInstance = Spawn(trailEffect, trailOffset, trailLife);

        AnimationState state = heroAnimation.AnimationState;
        state.ClearTracks();
        currentTrack = state.SetAnimation(0, attackAnimation, false);
    }

    private void OnSpineEvent(TrackEntry entry, Spine.Event spineEvent)
    {
        // 只处理当前施法的那条 TrackEntry，避免混出/旧轨道的同名事件
        if (entry != currentTrack)
            return;

        if (spineEvent.Data.Name == releaseStartEventName)
        {
            // 只接受 Windup → Releasing 的一次转换，防止重复生成
            if (phase != AttackPhase.Windup)
                return;

            phase = AttackPhase.Releasing;
            chargeInstance = Spawn(chargeEffect, chargeOffset, chargeLife);
            Spawn(spikeEffect, spikeOffset, spikeLife);
        }
        else if (spineEvent.Data.Name == releaseEndEventName)
        {
            // 只接受 Releasing → Finishing 的一次转换
            if (phase != AttackPhase.Releasing)
                return;

            phase = AttackPhase.Finishing;
            Spawn(flashEffect, flashOffset, flashLife);
        }
    }

    private void GuardExternalTrackChange()
    {
        if (phase == AttackPhase.Idle || heroAnimation == null || heroAnimation.AnimationState == null)
            return;

        TrackEntry track = heroAnimation.AnimationState.GetTrack(0);
        if (track == null || track != currentTrack || currentTrack.IsComplete)
        {
            // 被外部脚本换掉了轨道，或者动画已经播完
            phase = AttackPhase.Idle;
            currentTrack = null;
            DestroyInstance(ref trailInstance);
            DestroyInstance(ref chargeInstance);
        }
    }

    private void CancelCurrentCast()
    {
        if (heroAnimation != null && heroAnimation.AnimationState != null)
            heroAnimation.AnimationState.ClearTracks();

        currentTrack = null;
        phase = AttackPhase.Idle;

        DestroyInstance(ref trailInstance);
        DestroyInstance(ref chargeInstance);
    }

    private GameObject Spawn(GameObject prefab, Vector3 offset, float life)
    {
        if (prefab == null)
            return null;

        // Offset 按 spawnRoot 的朝向旋转，但不乘 spawnRoot 的缩放。
        // 这样即使 Hero 根节点是 0.2 倍，Offset 仍然和原预制体的局部坐标一致。
        Vector3 worldPosition = spawnRoot.position + spawnRoot.rotation * offset;
        GameObject instance = Instantiate(prefab, worldPosition, spawnRoot.rotation);
        instance.transform.localScale = spawnScale;

        PlayAll(instance);

        if (life > 0f)
            Destroy(instance, life);

        return instance;
    }

    private static void PlayAll(GameObject instance)
    {
        // 拖尾预制体：播放根节点上的 Animator
        foreach (Animator animator in instance.GetComponentsInChildren<Animator>(true))
        {
            if (animator.runtimeAnimatorController == null)
                continue;

            animator.Rebind();
            animator.Update(0f);
            animator.Play(0, 0, 0f);
        }

        // 蓄力/闪光/尖刺：从头发射
        foreach (ParticleSystem particle in instance.GetComponentsInChildren<ParticleSystem>(true))
        {
            particle.Clear(true);
            particle.Play(true);
        }

        // 拖尾：清掉实例化前的残留点
        foreach (TrailRenderer trail in instance.GetComponentsInChildren<TrailRenderer>(true))
        {
            trail.Clear();
            trail.emitting = true;
        }
    }

    private static void DestroyInstance(ref GameObject instance)
    {
        if (instance != null)
            Destroy(instance);

        instance = null;
    }
}
```

#### 6.5.4 代码中的几个关键点

1. **`entry != currentTrack` 过滤**
   - 不要只按动画名过滤。旧轨道混出时也可能触发同名事件；用当前 `TrackEntry` 引用过滤最稳。
   - 如果以后同一个动画在 0 号轨道被重播，旧 TrackEntry 和新 TrackEntry 不是同一个对象，引用过滤能区分。

2. **`ClearTracks()` 而不是只 `SetAnimation`**
   - `ClearTracks()` 会立即移除旧轨道，旧动画的 `VFX_ReleaseEnd` 不会继续触发。
   - 如果只 `SetAnimation` 并保留混出，旧轨道可能在混出期间继续推进事件。

3. **事件里直接生成**
   - 因为生成位置只依赖 `spawnRoot + Offset`，不读骨骼，所以不需要 `OnMeshAndMaterialsUpdated` 延迟生成。
   - 事件触发时直接 Instantiate 即可；位置不会受骨骼世界变换影响。

4. **`GuardExternalTrackChange()`**
   - 旧测试脚本的 I/P 键会 `ClearTracks` 并播放别的动画；这个检查能让新脚本及时发现“我的施法轨道被外部换掉了”，回到 Idle，避免状态卡住。
   - 测试 U 时仍然建议禁用旧脚本，减少干扰。

5. **`spawnScale = 1`**
   - 旧测试脚本把实例 `localScale` 设为 1，覆盖了预制体根节点的 5 倍缩放，所以当前场景里看到的是 1/5 大小。
   - 新脚本也设为 1，视觉大小和旧测试一致；如果要按预制体原始大小，设为 5，并同步调整 Offset。
   - 特效作为顶层物体生成，不继承 Hero 的 0.2 缩放。

6. **`ParticleSystem.Play(true)` 不会激活未激活的 GameObject**
   - 蓄力 01 下的 `粒子_亮`、`粒子_暗`、`血块` 当前是 inactive；如果希望它们参与，需要在预制体里手动激活。
   - 脚本只负责播放已激活的粒子系统。

### 6.6 和现有 `EffectPlayTester` 共存

- 测试 U 时，先禁用旧的 `EffectPlayTester` 组件。
- 如果之前按过 P，旧脚本可能仍持有 `Trigger` 订阅；禁用组件不会自动退订。请重新加载场景/重新进入 Play 模式，或临时移除旧脚本组件。
- 旧脚本的 I 键也会播放 `AttackAll` 并 `ClearTracks`，会和新 U 抢 0 号轨道。
- 旧脚本的 P 键会订阅 `AttackAll` 的 `Trigger`，在 0.833s 生成 Hit 特效，可能和新施法重复。
- 等新逻辑验证完，再决定：
  - 保留旧脚本做 I/O/P 回归测试，但不要和新 U 同时按；
  - 或者把旧 Hit 测试改成 `AttackSP`；
  - 或者把旧脚本从正式流程移除，只保留新脚本。
- 长期看，VFX 监听逻辑和测试按键应该分开，避免多个脚本同时操作同一个 `AnimationState`。

### 6.7 测试清单

1. **基础时序**
   - 按 U：拖尾立即出现，Spine 播放 `AttackAll`。
   - 0.233s：蓄力和尖刺出现。
   - 0.766s：闪光出现。
   - 动画结束：状态回到 Idle，U 可以再次触发。

2. **不可打断窗口**
   - 在 0 ~ 0.233s 内连按 U：当前施法不中断，没有新的拖尾/蓄力叠加。

3. **可打断窗口**
   - 在 0.233s ~ 0.766s 内按 U：旧施法停止，旧拖尾/蓄力被清理，新拖尾出现，新施法开始。
   - 旧闪光不出现。

4. **闪光后打断**
   - 在 0.766s 之后按 U：新施法开始；旧闪光可以继续播完。

5. **StartDelay 验证**
   - 在 Inspector 里逐个检查蓄力/闪光的子 ParticleSystem，确认 Start Delay 都是 0。
   - 事件触发时，蓄力/闪光应该立刻开始，而不是再等 0.233/0.766。

6. **缩放验证**
   - 新特效的视觉大小和旧测试一致（如果 `spawnScale = 1`）。
   - 拖尾根节点的 5 倍缩放没有把效果放大 5 倍。
   - Hero 根节点的 0.2 缩放没有把 Offset 缩小。

7. **位置验证**
   - 用 `spawnRoot = castSpawnPoint` 时，蓄力/闪光的位置应该和原整体预制体基本一致。
   - 如果改用 Hero 根节点，当前场景它与 `castSpawnPoint` 重合，不需要额外偏移；只有以后移动了 `castSpawnPoint` 才需要合并它的局部偏移。
   - 角色旋转后，Offset 应该跟着朝向旋转。
   - 角色移动时，特效不会跟随（本方案的预期行为）。

8. **旧 Trigger 验证**
   - 禁用旧 `EffectPlayTester` 后，`AttackAll` 在 0.833s 的 `Trigger` 不应该生成任何新东西。
   - 如果旧脚本仍启用，确认 P 键监听没有在 U 施法期间触发重复尖刺。

9. **事件名验证**
   - 在 `OnSpineEvent` 里临时加 `Debug.Log`，确认 0.233/0.766 各触发一次，且 TrackEntry 是当前施法。
   - 确认没有重复触发（例如同一次施法收到两次 `VFX_ReleaseStart`）。

10. **可见性/更新模式**
    - 确认 `SkeletonAnimation` 的 Update Mode 是 Full Update；如果角色不可见且更新模式被限制，事件可能不触发。
    - 确认 `timeScale` 变化时，事件和粒子时间仍然同步（都受 scaled time 影响）。

---

## 7. 风险与注意事项

1. **`AttackAll` 的旧 `Trigger`**
   - 它在 0.833s，和新事件不冲突，但旧 `EffectPlayTester` 可能监听它。
   - 测试 U 时禁用旧脚本，或者不要按 P。
   - 旧脚本没有在 `OnDisable` 里退订事件；如果之前按过 P，禁用组件后订阅可能仍然存在。最稳妥是重新加载场景/重新进入 Play 模式。
   - 不要把新事件命名成 `Trigger`，否则无法区分。

2. **StartDelay 必须全部清零**
   - 蓄力 8 个、闪光 7 个 ParticleSystem 都有 0.233/0.766 的延迟。
   - 只清根节点会导致子节点再延迟一次。

3. **根节点 5 倍缩放**
   - 原预制体根节点 scale = 5；旧测试脚本把实例 scale 设为 1，所以场景里看到的是 1/5。
   - 新脚本 `spawnScale = 1` 保持同样行为；改成 5 时 Offset 也要同步乘 5。
   - 特效作为顶层物体生成，不继承 Hero 的 0.2 缩放。

4. **拖尾 clip 路径**
   - clip 的路径是 `拖尾01`；拆分时保留这个子节点和根节点 Animator。
   - 如果删除根节点、把 `拖尾01` 提升为根，clip 绑定会失效，需要重新编辑动画路径。

5. **Offset 双重应用**
   - 如果拆分段保留了原来的局部位置，又把同样的值填进 Offset，位置会叠加。
   - 推荐：分段根节点清零，原局部位置写进 Offset；不要两边都保留。

6. **`spawnRoot` 的缩放**
   - 使用 `spawnRoot.position + spawnRoot.rotation * offset`，不要直接用 `TransformPoint`，避免 Hero 的 0.2 缩放把 Offset 缩小。
   - 如果 `spawnRoot` 是 scale = 1 的顶层 `VfxRoot`，两种写法等价。

7. **角色翻转**
   - 如果角色通过负 scale 左右翻转，Offset 的 X 符号和生成朝向可能需要额外处理。
   - 测试阶段先按当前朝向调好；正式接入时再补翻转逻辑。

8. **SortingGroup / SortingLayer**
   - 原特效有明确的 SortingLayerID 和 SortingOrder。
   - 特效作为顶层物体生成，不要挂到 Hero 的 SortingGroup 下，避免排序改变。

9. **对象生命周期**
   - 打断时销毁旧拖尾/蓄力；旧闪光/尖刺如果已经生成，可以让它们自然结束。
   - 如果以后接对象池，`PlayAll` 里的 `Clear/Play` 需要保留，避免复用实例带上一轮的粒子。

10. **动画状态被外部替换**
    - 旧脚本的 I/P 键或其他系统可能清空轨道；新脚本要用 `GetTrack(0)` 检查当前轨道，避免状态卡死。

11. **事件名拼写**
    - Spine 事件名区分大小写；建议用常量 + `[SpineEvent]` 下拉，避免手输错误。

---

## 8. 推荐落地顺序

1. 在 `AttackAll` 上加 `VFX_ReleaseStart` / `VFX_ReleaseEnd`，保留原来的 `Trigger`。`role.json` 已直接写入；如果以后从 Spine 工程重新导出，需要在 Spine 工程里补上，否则会被覆盖。
2. 拆分三个特效预制体，清掉所有子 ParticleSystem 的 StartDelay，Play On Awake 改为 false。
3. 在场景里配置 `spawnRoot`（建议用原来的 `castSpawnPoint`）和四个 Offset。
4. 暂时禁用旧 `EffectPlayTester`，用 U 键测试新脚本。
5. 对照原整体预制体，调 `chargeOffset` / `flashOffset` / `spikeOffset`，让位置一致。
6. 验证打断规则、StartDelay、缩放和旧 Trigger 冲突。
7. 逻辑稳定后，再决定旧测试脚本是保留、改 Hit 动画，还是移除。

---

## 附：关键文件

- [EffectPlayTester.cs](file:///c:/Project/AbyssFXTest01/Assets/Scripts/EffectPlayTester.cs)
- [vfx_warrior_cast_aoe_01.prefab](file:///c:/Project/AbyssFXTest01/Assets/effect/Prefabs/vfx_warrior_cast_aoe_01.prefab)
- [vfx_warrior_spike_multi_01.prefab](file:///c:/Project/AbyssFXTest01/Assets/effect/Prefabs/vfx_warrior_spike_multi_01.prefab)
- [vfx_warrior_cast_aoe_01.anim](file:///c:/Project/AbyssFXTest01/Assets/effect/Animations/vfx_warrior_cast_aoe_01.anim)
- [role.json](file:///c:/Project/AbyssFXTest01/Assets/TestSpine/Role/role.json)
