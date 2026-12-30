[h1]态势感知叠加 / SA Overlay[/h1]
将游戏原有态势信息直观叠加呈现，减轻信息调取负担，专注战术决策。
[b]GitHub：[/b][url=https://github.com/YoakeLight/SeaPower-SAOverlay]https://github.com/YoakeLight/SeaPower-SAOverlay[/url]

[h2]功能[/h2]
[list]
[*][b]范围环：[/b]视觉、对空搜索雷达（R0.5 / R10 / R200）、对面搜索雷达（R1000）、被动声呐和防空导弹最大射程。
[*][b]发现连线：[/b]显示友方传感器到接触的探测关系；选中友方时可看它发现了谁，选中接触时可反向看是谁发现了它；按传感器优先级排序和着色。
[*][b]噪声详情：[/b]在单位标签上追加宽带、窄带、空噪和主动声呐信息。
[*][b]阵营标注：[/b]按真实关系自动覆盖地图显示阵营，减少重复手动标注。
[/list]
范围环、发现连线和噪声详情都可以在设置中切换 [b]Off / Selected / All[/b]；阵营标注可单独开关。

[h2]安装[/h2]
在 Steam 创意工坊订阅即可；启动游戏后，在游戏性设置页底部可以找到 SA Overlay 选项。前提是游戏已安装 BepInEx / Keel。

[h2]关于范围[/h2]
范围环是[b]参考模型[/b]，不是对每个实际目标的精确探测预测：视觉环按半大型海面/地面目标参考，并受天气、光照和云量遮挡影响；对空环是指定 RCS 下的理论最大包线；水面 R1000、被动声呐和 SAM 分别使用游戏参考值。完整公式和已知限制见 GitHub 仓库中的 SPEC.md。

[hr][/hr]
[h1]SA Overlay[/h1]
Presents the game's existing situational information as an intuitive overlay, reducing the burden of information retrieval and helping players focus on tactical decisions.
[b]GitHub: [/b][url=https://github.com/YoakeLight/SeaPower-SAOverlay]https://github.com/YoakeLight/SeaPower-SAOverlay[/url]

[h2]Features[/h2]
[list]
[*][b]Range ring: [/b]visual, air search radar (R0.5 / R10 / R200), surface search radar (R1000), passive sonar and maximum SAM range.
[*][b]Detection links: [/b]show sensor-to-contact detection relationships between friendly units and contacts; selecting a friendly unit shows what it has detected, and selecting a contact shows which friendly units have detected it; ordered and colored by sensor priority.
[*][b]Noise Detail: [/b]appends broadband, narrowband, air noise and active sonar information to unit labels.
[*][b]Side Mark: [/b]automatically applies the real relationship to the map display relation, reducing repeated manual marking.
[/list]
Range ring, detection links and Noise Detail can each be switched between [b]Off / Selected / All[/b] in the settings; Side Mark has its own On / Off switch.

[h2]Installation[/h2]
Subscribe on Steam Workshop and launch the game; the SA Overlay options will appear at the bottom of the gameplay settings page. BepInEx / Keel must already be installed.

[h2]About the ranges[/h2]
The rings are [b]reference models[/b], not exact detection predictions for every real target: visual rings use a semi-large surface/ground target as the reference and account for weather, light and cloud cover; air rings are theoretical maximum envelopes for the stated RCS; Surface R1000, passive sonar and SAM use their respective in-game reference values. See SPEC.md in the GitHub repository for the full formulas and known limitations.
