# SA Overlay 实现规格

本文件是 SA Overlay 当前实现的功能规格与检查依据。

## 1. 项目标识与真源

- 名称：中文「态势感知叠加」；英文 `SA Overlay`。
- 插件：`BepInPlugin("yoakelight.saoverlay", "SA Overlay", "1.0.0")`；程序集与 DLL `SAOverlay.dll`；命名空间 `SAOverlay`；插件类 `SAOverlayPlugin`。
- 项目根（源码、文档与封面真源）：本目录（`SAOverlay` 项目目录，与游戏交付目录分离；下称“项目根”）。
  - `SAOverlay.cs`（唯一源码）、`SAOverlay.dll`（构建产物）、`_info.ini`（模组信息）、`thumbnail.jpg`（封面）、`generate_cover.py`（封面生成脚本；在本目录运行即重新生成 `thumbnail.jpg`）、`README.md`、`SPEC.md`、`VISION.md`、`AGENT.md`、`LICENSE`。
  - `SAOverlay.cs` 内部按职责分组类型，最终只输出单个 `SAOverlay.dll`。
- 交付目录（游戏加载与 Workshop 上传读取）：游戏根目录下 `Sea Power_Data\StreamingAssets\SAOverlay\`；只放 `_info.ini`、`SAOverlay.dll`、`thumbnail.jpg`，不放源码、文档或构建中间产物。
- 配置：`BepInEx\config\yoakelight.saoverlay.cfg`。
- 日志：Keel 日志 `BepInEx\Keel-log.txt`（旧日志为 `Keel-log.N.txt`）。
- 加载方式：Keel 扫描 `StreamingAssets` 下的模组目录；游戏版本要求见 `_info.ini` 的 `GreaterThanEqualToVersion=0.9.0`。
- `_info.ini` 文案：`Name=SA Overlay` / `Name=态势感知叠加`；`Description=将游戏原有态势信息直观叠加呈现，减轻信息调取负担，专注战术决策。` / 英文 `Presents the game's existing situational information as an intuitive overlay, reducing the burden of information retrieval and helping players focus on tactical decisions.`。
- 版本：本次发布 `1.0.0`（范围环、发现连线、噪声详情、Side Mark）；后续对外变更再递增 `PluginVersion` 与程序集版本。

## 2. 配置与界面

游戏性设置底部依次增加八行（顺序固定），每行由英文标签 + 下拉框组成；选项名、下拉值、cfg 注释只用英文：

| 配置键（`[General]`） | 界面标签 | 默认 | 说明文案（cfg 注释） |
|---|---|---|---|
| `VisualRingMode` | `Visual Ring` | `Selected` | `Visual Ring: Off, Selected or All.` |
| `AirRadarRingMode` | `AirRadar Ring` | `Selected` | `AirRadar Ring: Off, Selected or All.` |
| `SurfaceRadarRingMode` | `SurfaceRadar Ring` | `Selected` | `SurfaceRadar Ring: Off, Selected or All.` |
| `PassiveSonarRingMode` | `Passive Sonar Ring` | `Selected` | `Passive Sonar Ring: Off, Selected or All.` |
| `SAMRingMode` | `SAM Ring` | `Selected` | `SAM Ring: Off, Selected or All.` |
| `SensorLineMode` | `Sensor Line` | `Selected` | `Sensor Line: Off, Selected or All.` |
| `NoiseDetailMode` | `Noise Detail` | `Selected` | `Noise Detail: Off, Selected or All.` |
| `SideMarkMode` | `Side Mark` | `Off` | `Side Mark: Off or On.` |

- 默认：五类范围环、`Sensor Line`、`Noise Detail` 为 `Selected`，`Side Mark` 为 `Off`。各功能互相独立；前七行取值 `Off`/`Selected`/`All`，`Side Mark` 取值 `Off`/`On`（无 3s/10s 延时）。五类范围环的 `Selected` = 只显示当前选中单位、`All` = 显示全部符合条件单位；发现连线的 `Selected`/`All` 规则见 §4.7；`Noise Detail` 与 `Side Mark` 规则见 §4.9、§4.10。
- 切换下拉项时立即更新内存状态并保存 cfg；值未变化时不写 cfg、不记日志；全部为 `Off` 时隐藏全部叠加层。
- 行标签 `MinWidth=150`；锚点为当前版本 `cb_WeaponFailuresEnabled`，添加到其所在游戏性选项面板末尾，使用统一补丁优先级 `250`；`TextBlockLabel` 缺失时按 anchor 样式回退，`cbLogLevelDebug` 模板缺失时按通用 ComboBox 样式回退。
- 模组全部 Harmony postfix（设置页注入、地图渲染、接触显示）统一使用 `SAOverlayPlugin.PatchPriority = 250`；该值只控制同一原方法上补丁的相对次序，不影响 Keel 的模组启动顺序。
- 配置键为 `SensorLineMode`；`NoiseDetailMode = Selected`、`SideMarkMode = Off`。

## 3. 绘制通用规则

- 范围环对象：`Selected` 仅当前选中单位；`All` 全部符合条件的友方（含己方）与已识别敌方；`Off` 关闭；中立不绘制；已摧毁、休眠、诱饵、水雷不绘制。发现连线的对象规则见 §4.7。
- 地图未解析时清空范围环目标缓存并停止绘制。
- 敌我同色：环、标签、填充都不按敌我改色（发现连线亦不按敌我改色）。类别色：对空白 `#FFFFFF`、对面黄 `#FFFF00`、被动声呐绿 `#00FF00`、SAM 红 `#FF0000`、视觉填充白。
- 环线与标签使用不透明类别预混色：选中 `100%` = 类别纯色；未选中 `50%` = 类别色 50% + 中性灰 `#808080` 50% 的不透明预混色：

| 类别 | 选中 100% | 未选中 50% |
|---|---|---|
| 对空雷达 白 | `#FFFFFF` | `#BFBFBF` |
| 对面雷达 黄 | `#FFFF00` | `#BFBF40` |
| 被动声呐 绿 | `#00FF00` | `#40BF40` |
| SAM 红 | `#FF0000` | `#BF4040` |

- `Selected` 模式只画选中单位，因此只出现 100% 纯色；`All` 下选中单位纯色、其余 50% 预混灰；无选中单位时全部 50% 预混灰。环与标签同色。
- 线型：对空/对面雷达与被动声呐：开启/展开 = 实线，宽 `1.0 UI px`；关闭/收起 = `"15 10"` 虚线，宽 `0.8 UI px`。Noesis 的 dash 长度按线宽倍数计：宽 1.0 时为实 15 / 空 10 UI px（周期 25，r=500 约 126 个 dash），宽 0.8 时缩为实 12 / 空 8 UI px（周期 20，r=500 约 157 个 dash）。SAM = 整环实线，宽 `1.0 UI px`。视觉 = 仅填充、无描边。4K/UiScale 0.9 下 1.0/0.8 UI px 约 1.8/1.44 物理 px；1080p/1.0 下约 1.0/0.8 物理 px。
- 开/关不改变颜色或透明度，只改变线型。
- 填充：视觉为 `#FFFFFF` 10%（alpha 26）；其余类别无填充。
- 标签：字号 `10 UI px`；无背景、无投影、默认字体、居中对齐；整圆标签在环顶正上方，扇区标签在弧中点径向外侧；标签与环/弧间隙 `2 UI px`（整圆：标签底边距环顶；扇区：标签包围盒边缘距弧中点）；颜色与所属类别环一致、不透明。格式：雷达 `<型号> <整数>nm <挡位>`；被动声呐 `<型号> <整数>nm`；SAM `<导弹名> <整数>nm`。标签层在环之上；超出地图外一定范围（-50 / map+50）隐藏；无标签间碰撞避让。标签锚点取几何投影（整圆水平居中于环心投影，纵向取最近采样点中的最高点；扇区取起止角中点）；锚点位于视界背面时隐藏该标签；重新测量前先将标签设为可见，避免折叠状态测得 0 宽高；可见状态下测量宽高非正或非有限、锚点坐标非有限、扇区锚点与环心重合时直接抛错，不采用固定尺寸或固定方向回退，由统一运行错误日志记录。
- 环心：雷达、视觉、SAM 取单位真实位置（`target.Position`）；被动声呐舰壳声呐（非拖曳、非 VDS）取单位位置，拖曳阵、变深声呐取各自 `sonar.SensorPosition`。
- 几何：每个环按屏幕半径自适应采样 `n = clamp(ceil(π·√(r/1.0)), 16, 128)`，目标弦高约 ≤0.5 UI px（4K/UiScale 0.9 下约 0.9 物理 px）；扇区 `samples = max(2, round(n × Span / 360))`。半径非正或非有限、采样投影失败、任一环点得到非有限坐标时直接抛错，不采用固定采样数或静默跳过整环的回退。环心位于视界背面时整环不绘制（视界遮挡，非投影错误）。整圆可见环点不足两个时不绘制；描边类别的单个环点位于视界背面时仅绘制可见分段，并在遮挡处断开，不改用采样顶点代替边界。扇区弧与两条径向边分别按可见性绘制：弧只要有可见采样段就绘制，不以可见采样点达到两个为门槛；径向边只要从可见环心到端点之间存在可见部分就绘制；相邻可见/不可见弧采样点之间以及径向边在视界处用二分逼近最后一个可见点并截断，整段不可见时才省略；可见端点处径向边与弧共用同一投影点。有效但远离视口的有限坐标不判为失败，仍由裁剪处理。扇区首尾方位按雷达起止角计算，离散采样只生成弧内部分段；同一雷达各 RCS 档位共享同一起止方位，径向边由半径最大的一档按最外档弧端点绘制一次直边，其他档只画弧；内档弧两端吸附到该共享直边上（保持各自屏幕半径），内档起止方位可随之微调，弧与直边相接且边界射线重合。范围环类别按视觉、被动声呐、对空雷达、对面雷达、SAM 的顺序绘制，同一类别内按目标顺序；每个扇区先画径向直边、再画弧，同一雷达多档 RCS 的弧按半径从最外到最内绘制，其他扇区只有一条弧，同样先画直边再画弧。`EmitClipped` 把大环/扇区几何裁到“视口 + 四周最大边”，不因坐标超出视口而整环剔除。

## 4. 各类别规格

### 4.1 视觉 `Visual Ring`

- 每个单位取“对海/对地参考距离最大”的一部可工作视觉传感器（光学或红外），只画 1 个环。
- 参考目标为半大型海面/地面目标：基础范围 `11nm`（`SemiLargeVisualNm`）、目标高度 `20m`（`TargetHeight`）；不是按实际目标逐个计算。
- 天气系数（全局）：雨 ×0.75、雪 ×0.5、雾 ×0.33（可叠乘）。
- 云量遮挡（参考海面目标高度 `0m`）：读取 `Environment.CloudsCoverage`；晴 1、少云 ×0.5、多云 ×0.25、阴天 ×0.001；观察者所在单位在云层内或云层上方（与海面目标分处云层上下）时乘该系数，低于云底不乘。阴天云层起止高度取 `CloudsManager.CloudParameters._cloudLayerBlendStartHeight` / `_cloudLayerBlendEndHeight`，其余按游戏默认高度；红外同样适用。
- 所有视觉传感器都乘该传感器 `_maxRangeMultiplier`；仅光学（非红外）再乘光照/夜视系数；红外不乘光照。
- 光照/夜视系数（与 `SensorUtils.ModifyVisualIdentificationRangeByEnvironmentalConditions` 一致）：`light = (sun<0.025?0.09:sun) + moon`；`sun<0.1` 加 `nightVisionLevel`、`sun<0.25` 加 `0.5×`、`sun<0.5` 加 `1/3×`；最后 `min(light,1)`；`sun`/`moon` 取 `DynamicSky.getSunlightIntensity()` / `getMoonlightIntensityVisualModifier()`。
- 水天线：`RadarCalculator.getRadarHorizon(视觉传感器高度, 20m, true, 0)`；简化下视：若环所属单位为空中单位且传感器高于 20m，则对海/地面参考距离乘 `_lookDownMultiplier`（不取水天线）；否则取 `min(范围, 水天线)`。不按实际目标距离/高度逐点判断 `IsInLookDown`。
- 不模拟：目标朝向/实际高度、地形遮挡、辐射控制（EMCON）、具体目标属性、干扰；云量遮挡只按固定海面目标高度近似，不按实际目标地形/云层视线逐目标判断。
- 样式：仅 `#FFFFFF` 10% 填充（alpha 26）；无描边、无标签；敌我同色；选中/未选中不影响填充。
- 填充几何：视觉环按闭合采样多边形填充，并裁剪到扩展视口；边界采样点全在裁剪框外但环覆盖视口时，仍应填满可见区域。任一点位于视界背面时不绘制该视觉环，不输出错误的局部填充。
- 全局光照按当前相机/选中单位位置计算，所有单位视觉环会一起变化；不单独按单位算光。

### 4.2 对空搜索雷达 `AirRadar Ring`

- 只考虑 `RadarType.Search` 与 `DirectedSearch` 且可工作的雷达；`role` 为 `Air` 或 `SurfaceAndAir` 的参与。
- 选取：按参考 RCS=10（`AirSelectRcs`）的实际探测距离 `RangeNm` 取最大；同距取传感器顺序靠前；每单位最多 1 部。
- 半径公式 `RangeNm(radar, rcs, surface=false)`：雷达方程 `(peakPower×1000×gain²×λ²×rcs / (minDetectableReturnPowerRadar×1000×(4π)³))^0.25` 得米，乘 `0.014880953` 得游戏单位，限 `_maxRange`，再除以 `27.559496` 得海里；对空不乘海况、不取水天线。该半径是指定 RCS 下的理论最大包线，不考虑目标高度、水天线、下视和高度档，不代表低空目标的实际探测距离。
- 三档 RCS：0.5 / 10 / 200 → 标签 `R0.5` / `R10` / `R200`；每档一个环。
- 样式：开启实线宽 1、关闭 `15-10` 虚线宽 0.8（UI px）；环与标签选中纯白 `#FFFFFF` / 未选中 `#BFBFBF`（敌我同色）；填充无；标签 `<型号> <整数>nm R0.5|R10|R200`。
- 扇区：`DirectedSearch` 且 `_horizontalViewArc` 跨度 `(0,360)` 时画扇区（起点 = 挂载朝向 + arc.x）；`arc.x > arc.y` 表示相对角跨 ±180°，跨度按 `arc.y - arc.x + 360` 计算；否则画整环；跨度 `>= 359.99°` 按整圆处理（防微小缺口的容差）。

### 4.3 对面搜索雷达 `SurfaceRadar Ring`

- 雷达范围与选取同 §4.2，但 `role` 为 `Surface` 或 `SurfaceAndAir`，按参考 RCS=1000（`SurfaceSelectRcs`）取最大；每单位最多 1 部。
- 半径 `RangeNm(radar, rcs=1000, surface=true)`：在 §4.2 基础上 `meters *= 0.85`（固定按 3 级海况参考），并取水天线限制：`min(..., getRadarHorizon(radar.SensorPosition.y, 20m, false, 0))`。
- 单档：标签 `R1000`，一个环。
- 样式：开启实线宽 1、关闭 `15-10` 虚线宽 0.8（UI px）；环与标签选中纯黄 `#FFFF00` / 未选中 `#BFBF40`（敌我同色）；填充无；标签 `<型号> <整数>nm R1000`。
- 扇区规则同 §4.2。

### 4.4 双用途雷达

`role == SurfaceAndAir` 的雷达同时参与对空与对面两类的选取与绘制。

### 4.5 被动声呐 `PassiveSonar Ring`

- **每部**可工作的被动声呐各画 1 个环，不取最大。
- 跳过：`_sonar == null`、`Inoperable`、主动专用（`_isActiveOnly`）、主动拦截（`_isActiveIntercept`）。不因 `IsActive`（主动开机）跳过；主动距离环不画。
- 距离：`PointValueSensorScorer.EstimatePassiveSonarRanges(sonar._systemName, target._sensorData, |target 速度|, target 是否潜艇)` 的 `.Weighted`（游戏内置加权参考，等价 `EstimatePassiveSonarRangeNmi`）；按 `PointValueTuning` 权重：QuietBoat 0.6 / LoudBoat 0.4，层下 0.6 / 层上 0.4，对 Quiet/Loud × 层上 30m/层下 150m 四组结果加权平均（合计权重 1：QuietAbove 0.24、QuietBelow 0.36、LoudAbove 0.16、LoudBelow 0.24）；本舰实际噪声/航速/是否潜艇/所用声呐参与；固定参考环境，不随实际位置、温跃层、海况、会聚区、具体目标属性变化；`Weighted <= 0` 不画。
- 样式：环与标签选中纯绿 `#00FF00` / 未选中 `#40BF40`（敌我同色）；开启实线宽 1、关闭 `15-10` 虚线宽 0.8 UI px；填充无；标签 `<型号> <整数>nm`。
- 状态：声呐开机且拖曳阵未收起 → 实线；关闭或收起 → `15-10` 虚线；开/关不改变颜色。
- 环心：舰壳声呐（非拖曳、非 VDS）取单位位置（`center`）；拖曳阵、变深声呐取各自 `sonar.SensorPosition`。
- 扇区：舰壳声呐（非拖曳、非 VDS，且 `_baffles != (0,0)`）按自身盲区画可见扇区（扣除盲区后的弧）；拖曳阵、变深声呐、盲区为 `(0,0)` 的声呐画整环。

### 4.6 防空导弹环 `SAM Ring`

- 只针对防空导弹：弹药 `Ammunition.Type.Missile`，且 `_targetType == AAW` 或 `_secondaryTargetType == AAW`，单位弹药数量 ≥1；只读游戏数据，不改运算。
- 每单位最多一组，取 `_launchRangesInUnity.y` 最大的一型（同值取先遍历到的）；半径 `nm = y / 27.559496`（与游戏 `AirStrike.GetMaxAirDefenseRangeNM` 同口径；是最大发射包线，不是对具体目标的有效范围）。
- 始终画 360° 整环：半径只取 `_launchRangesInUnity.y`，与游戏 `GetMaxAirDefenseRangeNM` 同口径；射界信息由游戏自身武器 hover 提供。
- 标签：`<导弹名> <整数>nm`（四舍五入）；导弹名用 `AmmunitionParameters._displayedName`，跟随玩家设置 `NatoNamesMode`（`Off`/`Weapons`/`Units`/`All`：启用且北约名非空用 `_natoDisplayedName`，否则 `_nativeDisplayedName`）；为空时退回弹药文件名。每单位一条标签，放环顶。
- 样式：环与标签选中纯红 `#FF0000` / 未选中 `#BF4040`（敌我同色；不随黄昏/夜间主题变化）；实线宽 1 UI px；无填充。
- 对象：`Selected` 仅选中单位；`All` 全部符合单位（友方含己方 + 已识别敌方；中立不绘制）；`Off` 关闭。

### 4.7 发现连线 `Sensor Line`

- 数据：玩家方（`Globals._playerTaskforce`）各友方单位的传感器当前保持的航迹；读取探测表 `PlottingTable.Vehicles` 中非玩家接触的 `CurrentTracks()`，按 `TrackComponent.Source` 归属到友方单位、`SensorType` 区分传感器。只画友方发现接触，不画敌方传感器对我方的发现；只读航迹来源与类型，不改探测/运算。地图未解析时清空航迹缓存并重置刷新计时，不刷新、不绘制连线。
- 仅处理：FCR 火控、搜索雷达 `SearchRadar`、主动声呐 `ActiveSonar`、被动声呐 `PassiveSonar`（含 `ActiveIntercept`）、视觉/红外 `Visual`、`ESM`；其他传感器类型不参与。
- 每个“友方单位 → 接触”关系只要至少一部受支持传感器有航迹就画一条；同一关系多部传感器按优先级只取最高的一条，不同友方对同一接触全部保留，不按距离隐藏较远发现者。优先级：**FCR > 搜索雷达 > 主动声呐 > 被动声呐 > 视觉/红外 > ESM**。
- 所有搜索雷达（`SearchRadar`）统一按**接触目标类型**分色，不区分空/面/双用途雷达，也不读取传感器 role：目标空中（`ObjectBase.isAirTarget()`：飞机、直升机、导弹、干扰物等）→ 白；目标非空中（水面、潜艇、陆地）→ 黄。FCR 无论目标类型均为火控红。
- 颜色（不透明；选中 100% 纯色，未选中 50% = 类别色 50% + 中性灰 `#808080` 50% 预混）：

| 类别 | 选中 100% | 未选中 50% |
|---|---|---|
| 搜索雷达 · 目标空中 | `#FFFFFF` | `#BFBFBF` |
| 搜索雷达 · 目标非空中 | `#FFFF00` | `#BFBF40` |
| 火控 FCR（任何目标） | `#FF0000` | `#BF4040` |
| 主动 / 被动声呐 | `#00FF00` | `#40BF40` |
| 视觉 / 红外 | `#949AA1` | `#8A8D90` |
| ESM（亮紫罗兰，自选） | `#E080FF` | `#B080BF` |

- 颜色来源：对空/对面/FCR/被动声呐与现有环色一致；主动声呐与被动声呐同用声呐绿；ESM 用自选亮紫罗兰 `#E080FF`（未选中 50% 预混 `#B080BF`）；视觉/红外固定使用 `#949AA1`（未选中 50% 预混 `#8A8D90`），不读取动态主题画刷。
- 线型与选中：ESM 用 `"15 10"` 虚线（按线宽倍数：选中 1.0 时 15/10 UI px、周期 25；未选中 0.8 时 12/8 UI px、周期 20）；其余全部直线；不透明、无箭头、无标签。线宽：选中 `1.0 UI px`，未选中 `0.8 UI px`（ESM 同样）。`Selected` 模式中显示的线都属于选中关系 → 100% 纯色 / `1.0 UI px`。`All` 模式中与选中单位（`Source == 选中单位`）或选中接触（`Target == 选中接触`）相关的线 → 100% / `1.0 UI px`；其余 → 50% 预混 / `0.8 UI px`；无选中时全部 50% / `0.8 UI px`。连线不按敌我改色。

- 模式（`SensorLineMode`）：
  - `Off`：不画发现连线。
  - `Selected`：选中玩家方单位（`_taskforce == Globals._playerTaskforce`）时，画该单位发现的全部接触（该单位传感器保持的航迹）；选中其他对象（敌方/中立/未识别/其他友方特遣队单位）时，反向画所有发现它的友方单位；未选中或没有相关航迹时不画；只单向。
  - `All`：画所有“友方单位 → 其发现的接触”的关系；并按上条标记选中相关线。
- 端点/层级：起点为探测方单位位置（`Position.Value`），终点为接触在探测表中的显示位置（`Vehicle.Position`，无效时退回其对象位置 `Target.Position`）；连线在范围环之下、标签之下（层级：连线 < 范围环 < 标签）；屏幕外线段按现有扩展视口裁剪（`ClipSegment`）；端点位于视界背面时不绘制，投影坐标非有限时抛错。
- 刷新：ECS 航迹关系缓存每 `0.25` 秒（实时）重建一次；范围环与连线几何每 Tick 全量重建；选中变化在缓存上每 Tick 即时过滤；不做丢失航迹记忆。
- 性能：`perf` 增加 `links` 计数；ECS 读取每 `0.25` 秒一次，建线每 Tick 一次；`All` 一次画出全部关系，开销以实测为准。

### 4.8 不绘制

- 火控/瞄准雷达（`RadarType.Targeting`）：不画范围环；可作为发现连线来源（`FCR` 红色）。
- 电子支援措施（ESM）：不画范围环；可作为发现连线来源（`ESM` 亮紫罗兰，`15-10` 虚线）。
- 主动声呐：不画主动距离环；其航迹可作为发现连线来源（与被动声呐同用声呐绿）。
- 上述五类范围环与发现连线之外当前不绘制。

### 4.9 噪声详情 `Noise Detail`

- 仅当 `NoiseDetailMode != Off` 时，在 `MapUnitViewModel.UpdateContactDisplay` 后向地图标签 `ContactInfoLine4` 追加噪声块并刷新标签尺寸（`BumpContentVersion`）；不满足条件时不再追加并恢复标签尺寸。游戏每次重建 Line4 时会重置自身文本，模组不保留上一次文本块。
- 选择或 Noise 模式变化时，通过 `MapUnitViewModel.Update` 后置检查将该标签置脏，最迟下一帧重新生成（`Off` 时清除自身块）；`DisplayState` 弱表按标签记录是否写入过噪声块。
- 范围：玩家/友方单位，以及带玩家本地声呐（主动/被动）探测来源的接触；其他目标不显示。
- 模式：
  - `Off`：不显示。
  - `Selected`（默认）：只显示**当前选中对象**的噪声，包括声呐探测到的接触；选中状态以地图单位自身的 `Selected` 为准，并兼容主/第二地图的 `SelectedObject`；该对象仍须符合上述玩家/友方/本地声呐范围，未选中或不符合则不显示。
  - `All`：显示所有符合上述范围的标签（不是所有敌方接触）。
- 内容：水面/水下宽带（3 子带）与窄带（螺旋桨/机械/齿轮）；空中目标 ≤500ft 显示噪声（通用 Noise 词条，含衰减）；主动声呐开机时追加主动声源级与频率；缺失值显示 `-`。
- 窄带为源级家族近似：读取当前环境后克隆一份，把 `_vlfNoiseSlopeDBPerDecade` 置 0，并向 `SonarAcoustics.TonalFamilyLine` 传最低频率/模式截止 `0`；显示的是源级谱线家族值，不是游戏按实际环境、水深/模式截止算出的传播后数值。宽带、空噪与主动声呐仍按游戏当前公式/参数。
- 正文术语取游戏本地化：宽带/窄带取 `BottomRow.AcousticBroadband`/`AcousticNarrowband` 冒号前词条，主动取 `UnitReference.FactActive`，空噪取 `MiniMap.PassiveSonarContact` 的通用噪声词；`dB`、`kHz`、冒号、括号与数值格式由模组硬编码；游戏缺键返回键名本身时按缺失处理并回退英文；不额外加入中英文切换；选项名、下拉值、cfg 注释只用英文。
- 只读目标状态与声学计算，不修改探测/运算；只在启用且通过模式的标签刷新时计算。

### 4.10 阵营标注 `Side Mark`

- 功能定位：替代玩家对已探测且可见接触的反复阵营识别与手动标注；实现读取游戏真实关系，是软件内综合性能/一致性的选择，不模拟 IFF 识别流程，也不新增探测数据。
- 模式（`SideMarkMode`）：`Off`（默认）/ `On`；每 `1.0` 秒扫描一次 `player.PlottingTable.Vehicles`，无延时/倒计时。切换为 `On` 后立即扫描一次；之后新接触在下一轮扫描标出（最多约 1 秒）。
- 资格：可见（`IsVisible` 且地图类型非 `Invisible`）、非休眠、未毁、非玩家自己、真实关系非 `Unknown`；跳过伪装目标（`_disguisedAs` 非空）与已有 `UnitTaskforce` 的目标。
- 每个扫描周期对符合资格的接触立即调用 `OverrideRelationship(player.RelationshipTo(target._taskforce))`（当前显示关系已等于真实关系时跳过）；不维护计时/连续可见列表，不等待阈值。
- 每个扫描周期覆盖接触的现有阵营标注（含手动标注）；关闭后停止标注并保留已有标注。只改地图显示关系，不改真实外交关系、探测或战斗运算。
- 注意：`OverrideRelationship` 写入 `ForcedRelationState`，`CurrentRelationship()` 返回它；游戏部分 AI/武器/告警逻辑也读取 `CurrentRelationship`，因此 Side Mark 可能间接被这些逻辑使用。真实外交关系、探测与声学计算未改；若要求严格零影响需另行设计。
- 空中编队：若资格接触属于空中编队，游戏 `OverrideRelationship` 可把同一显示关系连带写入同编队其它空中单位，并可能刷新或重排联系人编号；这些单位不再逐一经过资格过滤，属于游戏标注语义。

## 5. 日志

- 启动：`SA Overlay 1.0.0 loaded; visual=<模式>, airRadar=<模式>, surfaceRadar=<模式>, passiveSonar=<模式>, sam=<模式>, sensorLine=<模式>, noiseDetail=<模式>, sideMark=<模式>`。
- 地图图层挂载：`SA Overlay layer attached to map.`。
- 切换选项：`SA Overlay modes: visual=<模式>, airRadar=<模式>, surfaceRadar=<模式>, passiveSonar=<模式>, sam=<模式>, sensorLine=<模式>, noiseDetail=<模式>, sideMark=<模式>`。
- 设置项警告（`LogWarning`，按内容去重）：`gameplay option controls not found`、`gameplay option parent not found`、`option injection failed: <异常>`。
- 运行错误（`LogError`，含异常类型与堆栈）：`Harmony setup failed: <异常>`（每次失败记录）；`map layer attach failed: <异常>`、`SA Overlay update failed: <异常>`、`SA Overlay noise detail failed: <异常>`、`SA Overlay side mark failed: <异常>`（按来源与异常去重，同一异常只记一次，后续不同异常仍会记录）。地图更新异常后隐藏该地图叠加层，避免保留上一帧路径或标签；后续 Tick 成功时恢复显示。隐藏失败另记 `SA Overlay hide failed: <异常>`（同一异常只记一次）。
- 性能日志：每 10 秒一条 `Info`，仅当任一类别开启（Tick 在跑）时写；空闲超过 5 秒重置窗口；格式：
  `perf(10s): ticks=N, avg=X ms, max=X ms, collect avg=X ms, max=X ms, rings avg=X, max=N, links avg=X, max=N, linkRefresh avg=X.XX ms, max=X.XX ms, collectRings avg=X.XX ms, max=X.XX ms, linkRender avg=X.XX ms, max=X.XX ms, ringDraw avg=X.XX ms, max=X.XX ms, gc0=N, modes=A/B/C/D/E/F`
  - `avg/max`：整个 Tick 的 CPU 耗时（收集 + 几何 + 标签 + 渲染）；`collect`：收集环/连线参数的总时间；`rings`：环数（SAM 每单位整环计 1）；`links`：发现连线数；`linkRefresh`：`LinkCollector.RefreshLinks` 每次重建的耗时（每次实际执行计一次，非每 Tick，包含在 `collect` 内）；`collectRings`：范围环收集阶段（`RingCollector.Collect`）；`linkRender`：`OverlayRenderer.RenderLinks`；`ringDraw`：环路径/几何/标签循环（`BuildGeometry`、`UpdateLabel` 等）；`gc0`：Gen0 GC 次数增量（口径见下）；`modes`：视觉/对空/对面/被动声呐/防空导弹/发现连线（`sensorLine`）。各阶段平均与最大值按每 Tick 统计（`linkRefresh` 除外）。`collect - collectRings` 即连线收集部分（含 `linkRefresh`）。噪声详情与 Side Mark 不属于地图 Tick，不混入 `perf`。
  - `gc0` 口径：连续统计窗口取本次性能日志与上一次性能日志之间的 Gen0 GC 增量；插件启动后的首个统计窗口、以及空闲超过 5 秒后的首个统计窗口固定为 `0`，仅用于建立基线，不表示该窗口内未发生 GC。
  - 开销：Tick 框架 5 次 `Time.realtimeSinceStartupAsDouble`（开始、环收集后、连线收集后、连线渲染后、结束）+ `LinkCollector.Collect` 在连线开启时 1 次读取 + 3 次阶段累加；不在环/接触循环内读时间；每 10 秒才拼接一次字符串并写一条日志，并仅在日志点读取 `GC.CollectionCount(0)`。`RefreshLinks` 每次实际刷新另有 2 次计时（约 4 次/秒）。`ticks` 含 `Update` 与 `ViewportChanged` 的调用。

## 6. 构建、交付与检查

构建（游戏未运行时也可构建）：用 .NET Framework 4 的 `csc.exe` 单独编译唯一的 `SAOverlay.cs`（不扫描其他 `.cs`），引用集为 `BepInEx`、`0Harmony`、`Seapower-Scripts`、`Noesis.NoesisGUI`、`UnityEngine.CoreModule`、`UnityEngine`、`netstandard`、`UniRx`、`Unity.Entities`、`Unity.Collections`、`Unity.Mathematics`、`System.Core`，保留 `/nowarn:1684`，输出单个 `SAOverlay.dll` 到项目根；仅使用上述引用，不引入其他依赖。`System.Core` 使用 .NET Framework 4 自带引用（csc 默认响应文件已包含时可不再显式添加）；其余引用从游戏目录 `BepInEx\core` 与 `Sea Power_Data\Managed` 取，不要再引用游戏目录下的 `System.Core.dll`，以免与默认框架引用冲突。
- 发现连线需读取 `TrackComponent`；csc 无法直接绑定其 `Unity.Entities` 泛型约束，源码通过反射取得 MethodInfo 并绑定 `ref` 委托读取。编译因此需要 `Unity.Entities`、`Unity.Collections`、`Unity.Mathematics` 引用并忽略 Unity 程序集与 .NET Framework 4 mscorlib 之间的 `CS1684` 警告。每张地图的 `LinkCollector` 在创建时绑定一次该委托。搜索雷达只按接触目标类型分色，不查传感器 role。
- 选项注入使用当前版本的单一锚点，样式资源缺失时保留当前运行时回退。
- 交付：只把项目根的 `_info.ini`、`SAOverlay.dll`、`thumbnail.jpg` 复制到交付目录，交付目录只保留这三个文件；校验 `Get-FileHash`（SHA-256）与项目根一致；更新 DLL 须在游戏关闭后进行。
- 检查清单：
  1. 构建退出码 0、无 error/warning；项目根的 `SAOverlay.dll`、`_info.ini`、`thumbnail.jpg` 与交付目录哈希一致；模组源码只有 `SAOverlay.cs`（无其他 `.cs` 或子目录模块；`generate_cover.py` 为封面生成脚本，不属于模组源码），无多余副本或备份；交付目录只有这三个文件。
  2. Keel 日志出现 `SA Overlay 1.0.0 loaded; ...`，无 `Error`/`Warning`（除 Keel 提示）；地图出现 `SA Overlay layer attached to map.`。
  3. 设置页八行标签正确、顺序正确（含 `Passive Sonar Ring`；最后两行为 `Noise Detail`、`Side Mark`）；新 cfg 默认前七项 `Selected`、`SideMarkMode = Off`；打开设置页不产生重复模式日志或重复 cfg 写入。
  4. `Off` 不画；`Selected` 只画当前选中单位；`All` 画全部友方/己方 + 已识别敌方；中立不画。
  5. 敌我同色；对空白、对面黄、声呐绿、SAM 红、视觉填充白。
  6. 视觉（11nm/白填充/无标签/天气/云量遮挡/光照/倍率/对海参考/下视/水天线）、对空（三档/R10 取最大/最大包线/扇区/整环）、对面（R1000/0.85/水天线/扇区）、被动声呐（每部一圈/游戏内置 `.Weighted` 加权参考（Quiet 0.6/Loud 0.4，层下 0.6/层上 0.4）/标签无后缀/盲区扇区/拖曳收起 `15-10` 虚线/环心：舰壳取单位位置、拖曳与变深取声呐位置）与 §4 一致。
  7. 防空导弹环：默认 `Selected` 下选中单位有 AAW 导弹（数量 ≥1）时，显示最远 AAW 导弹的 360° 最大射程整环，半径 = `_launchRangesInUnity.y` 换算 nm；环与标签选中 `#FF0000` / 未选中 `#BF4040`（敌我同色；不随黄昏/夜间主题变化）；标签 `<导弹名> <整数>nm` 跟随 NATO 名称设置；无 AAW 导弹不画。
  8. 对空/对面雷达与被动声呐：开/展开 = 实线宽 1、关/收起 = `15-10` 虚线宽 0.8（UI px）；环线与标签用不透明预混色：选中 100% 纯色（白/黄/绿）、未选中 50% 预混灰（`#BFBFBF`/`#BFBF40`/`#40BF40`）；`All`/`Selected` 均生效；SAM 整环：选中 `#FF0000` / 未选中 `#BF4040`；视觉 10% 填充；损坏/主动专用/主动拦截范围环不画；火控/ESM/主动声呐航迹按 §4.7 可作发现连线来源。
  9. 性能日志每 10 秒出现，包含 `links`、`linkRefresh avg/max`、`collectRings/linkRender/ringDraw` 各阶段 avg/max、`gc0` 与六项 `modes`（最后一项名为 `sensorLine`）；大单位 All 场景下可据此定位峰值阶段并观察 GC；默认 `Selected` 下开销可忽略。
  10. 改设置后 cfg 持久化；重启后模式保留。
  11. 环线/标签不透明：选中 = 纯色 100%（白/黄/绿/红），未选中 = 50% 预混灰（`#BFBFBF`/`#BFBF40`/`#40BF40`/`#BF4040`）；`All` 下选中纯色、其余预混灰；`Selected` 仅选中（纯色）；开/关由实线/`15-10` 区分，不改变颜色；标签随环；开/整环实线宽 1 UI px、关/收起虚线宽 0.8 UI px；标签间隙 2 UI px；视觉 10% 半透明填充。
  12. 发现连线：`Off` 无连线；`Selected` 时选玩家方单位只画它发现的接触、选其他对象反向画所有发现它的友方、只单向；`All` 画全部友方→接触关系并区分选中相关线；同一关系任意一部受支持传感器有航迹就画一条，多传感器按 `FCR > 搜索雷达 > 主动声呐 > 被动声呐 > 视觉 > ESM` 取最高；搜索雷达全按目标类型分色（空中白、非空中黄），FCR 恒红，主动/被动同绿，视觉/红外固定 `#949AA1`，ESM 亮紫罗兰；选中 100% / 1.0 UI px，`All` 未选中 50% 预混 / 0.8 UI px；ESM 为 `"15 10"` 虚线（按线宽倍数缩放）、其余直线，无标签箭头，线在范围环下、标签下；不按敌我/距离改色或隐藏；不阻塞/不报错。
  13. Noise Detail：`Off` 不显示；`Selected` 只显示当前选中对象（包括选中的声呐探测接触）且只对玩家/友方或本地声呐探测到的接触生效；`All` 显示全部适用范围；正文跟随游戏语言，选项/取值/cfg 注释为英文；切换选择/模式后最迟下一帧刷新，关闭或切走后无残留噪声块；只读不报错。
  14. Side Mark：`Off` 不标注；`On` 按 1 秒扫描立即标注合格接触（无 3s/10s 延时；切换 `On` 立即扫描，新接触最多约 1 秒）；覆盖手动标注、关闭保留已有标注；伪装（`_disguisedAs` 非空）、已有 `UnitTaskforce`、休眠/不可见/非玩家目标不标；只改地图显示关系；空中编队可能整体生效并刷新编号。

## 7. 文件与维护

- 模组源码为唯一 `SAOverlay.cs`（封面由独立脚本 `generate_cover.py` 生成），文件内按职责分组类型：`SAOverlayPlugin`（入口与生命周期）、`OverlaySettings`（配置）、`Ring`/`LineLink` 模型与 `RingSlot`/`LinkSlot`（数据与渲染槽）、`GameAccess`/`GameUIAccess`/`TrackAccess`/`GameEnvironment`/`SystemNameCache`（游戏与 UI 访问适配）、`NoiseModel`/`NoiseLabelText`（噪声模型与文本）、`RingCollector`/`LinkCollector`/`OverlayRenderer`/`OverlayPalette`/`RingMapView`/`RingOverlay`（叠加层收集与渲染）、`PerfMonitor`（性能统计）、各 `*Patch`（Harmony 挂接）与 `SideMarkOverlay`（自动标注）；最终仍构建为单个 `SAOverlay.dll`。
- 规格变更：先更新本文件，再改实现。
- 不改原版游戏运算机制：范围环/发现连线/噪声只读游戏状态；Side Mark 仅调用 `OverrideRelationship` 改地图显示关系，不修改真实外交关系、探测或声学计算；部分游戏 AI/武器/告警逻辑也读取该显示关系，可能间接使用（见 §4.10）。
- 本文件与代码不一致时，以本文件为准。
- 代码注释：文件开头或定义上方单行简体中文；不写字段注释、方法体内注释、注释掉的代码、待办或变更历史。
- 注释与文案：代码注释简体中文；选项名/下拉值/cfg 注释只用英文；噪声标签正文跟随游戏语言；模组新增的日志用英文；声呐统一用「声呐」；单位用 nm/海里。

## 8. 范围外与后续

- 当前版本只实现本文件列出的功能。
- 版本保持 `1.0.0`。
- 已知限制：Equirect 投影下跨 ±180° 日界线的环、扇区或发现连线不做经度展开，可能在地图边缘断开或横穿地图；Orthographic 投影下整圆跨视界时按可见采样点断开，不做扇区式二分，末端最多差一个采样步长；采样数按正北方向屏幕半径估算，高纬或球面边缘可能偏大；雷达/声呐的跨度 0 退化输入当前按整圆处理（当前数据无此组合）；海况固定按 3 级；视觉环以半大型海面/地面目标（20m）为参考，空中单位按对海下视简化、非空中单位取水天线，不按实际目标高度/地形逐目标计算；云量遮挡按固定海面参考目标（0m）与观察者单位高度近似，不按实际目标地形/云层视线逐目标判断；对空环为指定 RCS 的理论最大包线，不代表低空实际探测距离；噪声窄带为源级家族近似，不按实际环境/水深截止计算传播后数值；这些参考模型不模拟目标实际高度/高度档、干扰、地形遮挡、实时海况与温跃层等（水面雷达按固定 20m 目标高度）。

## 9. 术语

- `nm`：海里；`V11`：视觉 11nm 档（仅内部档位，不显示为标签）；`R0.5/R10/R200/R1000`：参考 RCS 档；`Weighted`：被动声呐游戏内置加权参考档（QuietBoat 0.6/LoudBoat 0.4，层下 0.6/层上 0.4；仅用于距离计算，不显示为标签）；`PointValueTuning`：游戏点值/评分系统的内部调参常量表，提供上述两个 0.6 权重。
- `SAM Ring` / SAM：防空导弹环（只含 AAW 导弹最大射程）；`AAW`：对空（防空）目标类型；`NatoNamesMode`：游戏玩家设置中的名称模式（Off/Weapons/Units/All）。
- `Sensor Line` / 发现连线：友方单位 → 其传感器当前航迹所保持接触的连线；仅处理 `FCR` 火控、`SearchRadar` 搜索雷达、`ActiveSonar` 主动声呐、`PassiveSonar` 被动声呐、`Visual` 视觉/红外、`ESM` 电子支援。搜索雷达按目标类型分色（空中白、非空中黄）；FCR 恒红；主动/被动同绿；视觉/红外固定 `#949AA1`；ESM 亮紫罗兰且为 `"15 10"` 虚线（按线宽倍数缩放）。
- `Noise Detail` / 噪声详情：地图标签下追加的宽带/窄带/噪声/主动声源级明细；`Off / Selected / All`，`Selected` 只显示当前选中对象；计算与内容见 §4.9，词条取游戏本地化。
- `Side Mark` / 阵营标注：按真实关系覆盖地图显示关系的可选功能；`Off / On`，每秒扫描，无延时；开启立即扫描一次。
- `TrackComponent`：游戏 ECS 航迹组件，`Source` 指向生成航迹的友方单位、`SensorType` 为传感器类别；`CurrentTracks()` 取车辆的当前航迹。
- `isAirTarget()`：`ObjectBase` 的空中目标判定（飞机/直升机/导弹/干扰物等）；搜索雷达线色中“空中”按此判定，其余（水面/潜艇/陆地）为非空中。
- `Selected`：范围环为仅当前选中单位；发现连线为选中友方时看它发现了谁、选中接触时看谁发现了它。`All`：范围环为全部符合条件的友方（含己方）与已识别敌方，发现连线为全部友方→接触关系。`Off`：关闭。
- 友方含己方；敌方=已识别且关系为 Hostile；中立不绘制。
