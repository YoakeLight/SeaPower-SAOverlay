// 态势感知叠加：绘制传感器与防空导弹参考范围、发现连线，并提供噪声详情和阵营标注。

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using MapControl;
using Noesis;
using SeaPower;
using SeapowerUI;
using SeapowerUI.ViewModels;
using Unity.Entities;
using UnityEngine;

[assembly: AssemblyTitle("SAOverlay")]
[assembly: AssemblyProduct("SAOverlay")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace SAOverlay
{
    // 管理插件生命周期、设置变化和补丁安装。
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public sealed class SAOverlayPlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "yoakelight.saoverlay";
        public const string PluginName = "SA Overlay";
        public const string PluginVersion = "1.0.0";
        internal const int PatchPriority = 250;

        internal static ManualLogSource Log;
        internal static OverlaySettings Settings { get; private set; }
        private static readonly HashSet<string> ReportedErrors = new HashSet<string>();

        private Harmony _harmony;

        // 初始化配置并分别安装各类补丁。
        private void Awake()
        {
            Log = Logger;
            Settings = new OverlaySettings(Config);
            _harmony = new Harmony(PluginGuid);
            InstallPatch(OptionsMenuPatch.Apply);
            InstallPatch(RenderedLayerPatch.Apply);
            InstallPatch(ContactDisplayPatch.Apply);
            LogModes("SA Overlay " + PluginVersion + " loaded; ");
        }

        // 安装一类补丁，单个目标失败不影响其余目标。
        private void InstallPatch(Action<Harmony> apply)
        {
            try
            {
                apply(_harmony);
            }
            catch (Exception e)
            {
                Log.LogError("Harmony setup failed: " + e);
            }
        }

        // 按来源和异常内容去重记录运行错误。
        internal static void LogErrorOnce(string source, Exception error)
        {
            if (!ReportedErrors.Add(source + "|" + error)) return;
            Log.LogError(source + ": " + error);
        }

        // 刷新地图叠加层和阵营标注。
        private void Update()
        {
            RingOverlay.Update();
            SideMarkOverlay.Update();
        }

        // 卸载补丁并移除全部地图内容。
        private void OnDestroy()
        {
            Settings.Disable();
            try
            {
                if (_harmony != null) _harmony.UnpatchSelf();
            }
            finally
            {
                RingOverlay.Clear();
            }
        }

        // 保存一项三态模式并同步图层状态。
        internal static void SetMode(SettingCategory category, RingMode mode)
        {
            if (!Settings.SetMode(category, mode)) return;
            if (!Settings.AnyMapLayerEnabled) RingOverlay.Hide();
            LogModes("SA Overlay modes: ");
        }

        // 保存阵营标注模式并使下一轮扫描立即执行。
        internal static void SetSideMarkMode(int index)
        {
            if (!Settings.SetSideMark(index)) return;
            SideMarkOverlay.ResetScan();
            LogModes("SA Overlay modes: ");
        }

        // 按固定字段顺序输出当前模式。
        private static void LogModes(string prefix)
        {
            OverlaySettings settings = Settings;
            Log.LogInfo(prefix + "visual=" + settings.VisualMode + ", airRadar=" + settings.AirRadarMode
                + ", surfaceRadar=" + settings.SurfaceRadarMode + ", passiveSonar=" + settings.PassiveSonarMode
                + ", sam=" + settings.SamMode + ", sensorLine=" + settings.SensorLineMode
                + ", noiseDetail=" + settings.NoiseDetailMode + ", sideMark=" + (settings.SideMark ? "On" : "Off"));
        }
    }

    // 表示关闭、仅选中和全部三种显示模式。
    internal enum RingMode
    {
        Off,
        Selected,
        All
    }

    // 标识七项三态设置。
    internal enum SettingCategory
    {
        Visual,
        AirRadar,
        SurfaceRadar,
        PassiveSonar,
        SAM,
        SensorLine,
        NoiseDetail
    }

    // 描述一项三态设置的外部键名和界面文案。
    internal sealed class ModeSettingDefinition
    {
        internal readonly SettingCategory Category;
        internal readonly string Key;
        internal readonly string Label;
        internal readonly string Description;

        internal ModeSettingDefinition(SettingCategory category, string key, string label)
        {
            Category = category;
            Key = key;
            Label = label;
            Description = label + ": Off, Selected or All.";
        }
    }

    // 集中保存所有配置及对应的内存状态。
    internal sealed class OverlaySettings
    {
        internal const string SideMarkLabel = "Side Mark";
        internal static readonly ModeSettingDefinition[] ModeDefinitions =
        {
            new ModeSettingDefinition(SettingCategory.Visual, "VisualRingMode", "Visual Ring"),
            new ModeSettingDefinition(SettingCategory.AirRadar, "AirRadarRingMode", "AirRadar Ring"),
            new ModeSettingDefinition(SettingCategory.SurfaceRadar, "SurfaceRadarRingMode", "SurfaceRadar Ring"),
            new ModeSettingDefinition(SettingCategory.PassiveSonar, "PassiveSonarRingMode", "Passive Sonar Ring"),
            new ModeSettingDefinition(SettingCategory.SAM, "SAMRingMode", "SAM Ring"),
            new ModeSettingDefinition(SettingCategory.SensorLine, "SensorLineMode", "Sensor Line"),
            new ModeSettingDefinition(SettingCategory.NoiseDetail, "NoiseDetailMode", "Noise Detail")
        };

        private readonly ConfigFile _config;
        private readonly ConfigEntry<RingMode>[] _entries;
        private readonly ConfigEntry<string> _sideMarkEntry;
        private readonly RingMode[] _values;
        private bool _sideMark;

        internal OverlaySettings(ConfigFile config)
        {
            _config = config;
            _entries = new ConfigEntry<RingMode>[ModeDefinitions.Length];
            _values = new RingMode[ModeDefinitions.Length];
            for (int i = 0; i < ModeDefinitions.Length; i++)
            {
                ModeSettingDefinition definition = ModeDefinitions[i];
                int index = (int)definition.Category;
                _entries[index] = config.Bind("General", definition.Key, RingMode.Selected, definition.Description);
                _values[index] = _entries[index].Value;
            }
            _sideMarkEntry = config.Bind("General", "SideMarkMode", "Off", "Side Mark: Off or On.");
            string stored = _sideMarkEntry.Value;
            _sideMark = stored == "On";
            string normalized = _sideMark ? "On" : "Off";
            if (stored != normalized) _sideMarkEntry.Value = normalized;
            _config.Save();
        }

        internal RingMode VisualMode { get { return _values[(int)SettingCategory.Visual]; } }
        internal RingMode AirRadarMode { get { return _values[(int)SettingCategory.AirRadar]; } }
        internal RingMode SurfaceRadarMode { get { return _values[(int)SettingCategory.SurfaceRadar]; } }
        internal RingMode PassiveSonarMode { get { return _values[(int)SettingCategory.PassiveSonar]; } }
        internal RingMode SamMode { get { return _values[(int)SettingCategory.SAM]; } }
        internal RingMode SensorLineMode { get { return _values[(int)SettingCategory.SensorLine]; } }
        internal RingMode NoiseDetailMode { get { return _values[(int)SettingCategory.NoiseDetail]; } }
        internal bool SideMark { get { return _sideMark; } }
        internal int SideMarkIndex { get { return _sideMark ? 1 : 0; } }

        internal bool AnyMapLayerEnabled
        {
            get
            {
                return VisualMode != RingMode.Off || AirRadarMode != RingMode.Off
                    || SurfaceRadarMode != RingMode.Off || PassiveSonarMode != RingMode.Off
                    || SamMode != RingMode.Off || SensorLineMode != RingMode.Off;
            }
        }

        // 更新一项三态配置，值相同时不保存。
        internal bool SetMode(SettingCategory category, RingMode mode)
        {
            int index = (int)category;
            if (_values[index] == mode) return false;
            _values[index] = mode;
            _entries[index].Value = mode;
            _config.Save();
            return true;
        }

        // 返回一项三态配置的当前值。
        internal RingMode GetMode(SettingCategory category)
        {
            return _values[(int)category];
        }

        // 更新阵营标注配置，值相同时不保存。
        internal bool SetSideMark(int index)
        {
            bool enabled = index == 1;
            if (_sideMark == enabled) return false;
            _sideMark = enabled;
            _sideMarkEntry.Value = enabled ? "On" : "Off";
            _config.Save();
            return true;
        }

        // 卸载时关闭内存状态而不改变持久化配置。
        internal void Disable()
        {
            for (int i = 0; i < _values.Length; i++) _values[i] = RingMode.Off;
            _sideMark = false;
        }
    }

    // 标识五类范围环。
    internal enum RingKind
    {
        Visual,
        AirRadar,
        SurfaceRadar,
        PassiveSonar,
        Sam
    }

    // 保存一个范围环的显示数据。
    internal sealed class Ring
    {
        internal RingKind Kind;
        internal GeoPosition Center;
        internal float RadiusNm;
        internal string Label;
        internal bool Enabled;
        internal bool Sector;
        internal float StartBearing;
        internal float Span;
        internal float[] SectorEdgesNm;
        internal bool DrawSectorEdges;
        internal bool Selected;

        internal Ring(RingKind kind, GeoPosition center, float radiusNm)
        {
            Kind = kind;
            Center = center;
            RadiusNm = radiusNm;
        }
    }

    // 按传感器优先级排列发现连线类别。
    internal enum LinkKind
    {
        FireControl,
        SearchRadar,
        ActiveSonar,
        PassiveSonar,
        Visual,
        Esm
    }

    // 保存一条发现关系的端点和样式数据。
    internal sealed class LineLink
    {
        internal ObjectBase Source;
        internal ObjectBase Target;
        internal Vehicle TargetVehicle;
        internal LinkKind Kind;
        internal bool Air;
        internal bool Selected;
    }

    // 用来源实体与接触编号标识唯一关系。
    internal struct LinkKey : IEquatable<LinkKey>
    {
        internal Entity Source;
        internal int TargetId;

        public bool Equals(LinkKey other)
        {
            return Source.Equals(other.Source) && TargetId == other.TargetId;
        }

        public override int GetHashCode()
        {
            return Source.GetHashCode() * 397 ^ TargetId;
        }
    }

    // 保存 All 模式目标及其真实位置。
    internal struct TargetCenter
    {
        internal ObjectBase Target;
        internal GeoPosition Center;
    }

    // 复用一个范围路径及其按需创建的标签。
    internal sealed class RingSlot
    {
        internal readonly Path Path;
        internal TextBlock Label;
        internal int StyleCode = -1;
        internal string LabelText;
        internal float LabelWidth;
        internal float LabelHeight;

        internal RingSlot()
        {
            Path = new Path();
            Path.IsHitTestVisible = false;
            Path.StrokeLineJoin = PenLineJoin.Round;
            Path.Visibility = Visibility.Collapsed;
        }
    }

    // 复用一个发现连线路径。
    internal sealed class LinkSlot
    {
        internal readonly Path Path;
        internal int StyleCode = -1;

        internal LinkSlot()
        {
            Path = new Path();
            Path.IsHitTestVisible = false;
            Path.StrokeLineJoin = PenLineJoin.Round;
            Path.Visibility = Visibility.Collapsed;
        }
    }

    // 定义游戏距离换算和参考传感器常量。
    internal static class OverlayConstants
    {
        internal const float UnitsPerNm = 27.559496f;
        internal const float TargetHeight = 20f / 67.2f;
        internal const float SemiLargeVisualNm = 11f;
        internal const float AirSelectRcs = 10f;
        internal const float SurfaceSelectRcs = 1000f;
    }

    // 适配地图解析、选中状态、单位关系和地图标签访问。
    internal static class GameAccess
    {
        private static readonly SensorSystem.SensorTypeSet SonarMask =
            SensorSystem.SensorTypeSet.ActiveSonar | SensorSystem.SensorTypeSet.PassiveSonar;
        private static readonly FieldInfo LabelField = typeof(MapUnitViewModel).GetField("Label", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        // 将地图控件解析为主地图或第二地图视图模型。
        internal static bool TryResolveMap(MapBase mapControl, out SceneMapViewModel map)
        {
            map = null;
            MainGameViewModel game = Globals._mainGameViewModel;
            if (game == null) return false;
            SeapowerUI.MapViewModel data = mapControl.DataContext as SeapowerUI.MapViewModel;
            if (data == null) return false;
            if (game.Map != null && game.Map.DisplayMap == data) map = game.Map;
            else if (game.SecondMap != null && game.SecondMap.DisplayMap == data) map = game.SecondMap;
            return map != null;
        }

        // 读取对应场景的选中对象。
        internal static bool TryGetSelection(SceneMapViewModel map, out ISelectableObject selected)
        {
            selected = null;
            if (Globals._mainGameViewModel.Map != null && map == Globals._mainGameViewModel.Map
                && Globals._mainGameViewModel.SelectedObject != null)
            {
                selected = Globals._mainGameViewModel.SelectedObject.Value;
            }
            if (selected == null && map.SelectedObject != null) selected = map.SelectedObject.Value;
            return selected != null;
        }

        // 读取未摧毁的选中游戏对象。
        internal static bool TryGetSelectedObject(SceneMapViewModel map, out ObjectBase selectedObject)
        {
            selectedObject = null;
            ISelectableObject selection;
            if (!TryGetSelection(map, out selection)) return false;
            selectedObject = GetBaseObject(selection);
            return selectedObject != null && !selectedObject.IsDestroyed;
        }

        // 将可选择对象转换为游戏对象。
        internal static ObjectBase GetBaseObject(ISelectableObject selected)
        {
            Vehicle vehicle = selected as Vehicle;
            return vehicle != null ? vehicle.BaseObject : selected as ObjectBase;
        }

        // 判断目标是否被全局、主地图或第二地图选中。
        internal static bool IsSelected(ObjectBase target)
        {
            MainGameViewModel game = Globals._mainGameViewModel;
            if (game == null) return false;
            var global = game.SelectedObject;
            if (global != null && GetBaseObject(global.Value) == target) return true;
            SceneMapViewModel main = game.Map;
            if (main != null && main.SelectedObject != null && GetBaseObject(main.SelectedObject.Value) == target) return true;
            SceneMapViewModel second = game.SecondMap;
            return second != null && second.SelectedObject != null && GetBaseObject(second.SelectedObject.Value) == target;
        }

        // 判断目标是否属于玩家或当前视图特遣队。
        internal static bool IsPlayerUnit(MapUnitViewModel instance, ObjectBase target)
        {
            Taskforce taskforce = target._taskforce;
            if (taskforce == null) return false;
            if (target.IsPlayerObject) return true;
            Taskforce our = instance.OurTaskforce;
            if (our == null) our = Globals._playerTaskforce;
            return taskforce == Globals._playerTaskforce || (our != null && taskforce == our);
        }

        // 判断目标与当前视图特遣队是否友好。
        internal static bool IsFriendlyUnit(MapUnitViewModel instance, ObjectBase target)
        {
            Taskforce taskforce = target._taskforce;
            if (taskforce == null) return false;
            Taskforce our = instance.OurTaskforce;
            if (our == null) our = Globals._playerTaskforce;
            return our != null && our.RelationshipTo(taskforce) == RelationsState.Friendly;
        }

        // 判断接触是否具有本地主动或被动声呐来源。
        internal static bool HasLocalSonar(Vehicle vehicle)
        {
            return vehicle != null && (vehicle.DetectingSensors & SonarMask) != SensorSystem.SensorTypeSet.Unknown;
        }

        // 通知地图标签内容尺寸已经变化。
        internal static void BumpLabel(MapUnitViewModel instance)
        {
            object label = LabelField.GetValue(instance);
            if (label != null) ((MapLabelCandidate)label).BumpContentVersion();
        }
    }

    // 适配设置页锚点和游戏样式资源。
    internal static class GameUIAccess
    {
        // 返回游戏性设置页的固定锚点。
        internal static CheckBox FindGameplayAnchor(OptionsMenuView view)
        {
            return view.FindName("cb_WeaponFailuresEnabled") as CheckBox;
        }

        // 返回锚点所在的设置面板。
        internal static Panel FindGameplayParent(CheckBox anchor)
        {
            return VisualTreeHelper.GetParent(anchor) as Panel;
        }

        // 应用游戏标签样式，缺失时继承锚点字体。
        internal static void ApplyLabelStyle(OptionsMenuView view, TextBlock label, CheckBox anchor)
        {
            Style style = view.TryFindResource("TextBlockLabel") as Style;
            if (style != null) label.Style = style;
            else
            {
                label.Foreground = anchor.Foreground;
                label.FontSize = anchor.FontSize;
            }
        }

        // 应用日志级别下拉框样式，缺失时使用通用样式。
        internal static void ApplyComboStyle(OptionsMenuView view, ComboBox combo)
        {
            ComboBox template = view.FindName("cbLogLevelDebug") as ComboBox;
            if (template != null && template.Style != null) combo.Style = template.Style;
            else
            {
                Style style = view.TryFindResource(typeof(ComboBox)) as Style;
                if (style != null) combo.Style = style;
            }
        }
    }

    // 为每张地图绑定 ECS 航迹组件的 ref 委托。
    internal sealed class TrackAccess
    {
        private delegate bool HasTrackDelegate(ref EntityManager manager, Entity entity);
        private delegate TrackComponent GetTrackDelegate(ref EntityManager manager, Entity entity);

        private readonly HasTrackDelegate _has;
        private readonly GetTrackDelegate _get;

        internal TrackAccess()
        {
            MethodInfo hasMethod = FindTrackMethod("HasComponent");
            MethodInfo getMethod = FindTrackMethod("GetComponentData");
            _has = Delegate.CreateDelegate(typeof(HasTrackDelegate), hasMethod, false) as HasTrackDelegate;
            _get = Delegate.CreateDelegate(typeof(GetTrackDelegate), getMethod, false) as GetTrackDelegate;
            if (_has == null) throw new InvalidOperationException("Unable to bind EntityManager.HasComponent<TrackComponent>.");
            if (_get == null) throw new InvalidOperationException("Unable to bind EntityManager.GetComponentData<TrackComponent>.");
        }

        // 安全读取实体上的航迹组件。
        internal bool TryGetTrack(ref EntityManager manager, Entity entity, out TrackComponent track)
        {
            if (!_has(ref manager, entity))
            {
                track = default(TrackComponent);
                return false;
            }
            track = _get(ref manager, entity);
            return true;
        }

        // 查找并封闭指定的航迹组件泛型方法。
        private static MethodInfo FindTrackMethod(string name)
        {
            MethodInfo method = typeof(EntityManager).GetMethod(name,
                BindingFlags.Instance | BindingFlags.Public, null, new Type[] { typeof(Entity) }, null);
            if (method == null) throw new MissingMethodException(typeof(EntityManager).FullName, name);
            return method.MakeGenericMethod(typeof(TrackComponent));
        }
    }

    // 读取视觉计算所需的游戏环境状态。
    internal static class GameEnvironment
    {
        // 返回雨雪雾共同作用的视觉距离系数。
        internal static float VisualWeatherFactor()
        {
            SeaPower.Environment environment = SeaPower.Singleton<SeaPower.Environment>.Instance;
            if (environment == null) return 1f;
            float result = 1f;
            if (environment.IsRaining) result *= 0.75f;
            if (environment.IsSnowing) result *= 0.5f;
            if (environment.IsFog) result *= 0.33f;
            return result;
        }

        // 返回观察者与海面目标之间的云量遮挡系数。
        internal static float VisualCloudFactor(float observerY)
        {
            SeaPower.Environment environment = SeaPower.Singleton<SeaPower.Environment>.Instance;
            if (environment == null) return 1f;
            string coverage = environment.CloudsCoverage;
            if (string.IsNullOrEmpty(coverage) || coverage == "clear") return 1f;
            float start = 15.87498f;
            float end = 17.2357f;
            float factor = 1f;
            if (coverage.Contains("scattered"))
            {
                end = 43.08924f;
                factor = 0.5f;
            }
            else if (coverage.Contains("broken"))
            {
                end = 65.76779f;
                factor = 0.25f;
            }
            else if (coverage.Contains("overcast"))
            {
                factor = 0.001f;
                SeaPower.CloudsManager manager = SeaPower.Singleton<SeaPower.CloudsManager>.Instance;
                SeaPower.CloudParameters parameters = manager != null ? manager.getCloudParameters() : null;
                if (parameters != null)
                {
                    start = parameters._cloudLayerBlendStartHeight;
                    end = parameters._cloudLayerBlendEndHeight;
                }
            }
            const float targetY = 0f;
            bool inside = (observerY > start && observerY < end) || (targetY > start && targetY < end);
            bool crossing = (observerY > end && targetY < start) || (observerY < start && targetY > end);
            return inside || crossing ? factor : 1f;
        }

        // 读取当前天空的日照和月光强度。
        internal static bool ReadSky(out float sun, out float moon)
        {
            sun = 0f;
            moon = 0f;
            SeaPower.DynamicSky sky = SeaPower.Singleton<SeaPower.DynamicSky>.Instance;
            if (sky == null) return false;
            sun = sky.getSunlightIntensity();
            moon = sky.getMoonlightIntensityVisualModifier();
            return true;
        }
    }

    // 按语言缓存已经请求过本地化名称的传感器。
    internal static class SystemNameCache
    {
        private static ConditionalWeakTable<SensorSystem, object> _loaded = new ConditionalWeakTable<SensorSystem, object>();
        private static string _language;

        // 返回传感器显示名，空名称回退到系统名。
        internal static string Get(SensorSystem system)
        {
            LanguageResourceHandler handler = Singleton<LanguageResourceHandler>.Instance;
            string language = handler != null ? handler.Language : null;
            if (!string.Equals(language, _language, StringComparison.Ordinal))
            {
                _loaded = new ConditionalWeakTable<SensorSystem, object>();
                _language = language;
            }
            object marker;
            if (!_loaded.TryGetValue(system, out marker))
            {
                system.LoadSystemName();
                _loaded.Add(system, new object());
            }
            string name = system.DisplayName.Value;
            return string.IsNullOrEmpty(name) ? system._systemName : name;
        }
    }

    // 保存一个目标本次计算得到的噪声显示值。
    internal sealed class NoiseLevels
    {
        internal bool IsAir;
        internal bool HasPassive;
        internal bool ActiveOn;
        internal float BroadbandTotal = NoiseModel.Missing;
        internal float[] Bands = { NoiseModel.Missing, NoiseModel.Missing, NoiseModel.Missing };
        internal float Propeller = NoiseModel.Missing;
        internal float Machinery = NoiseModel.Missing;
        internal float Gear = NoiseModel.Missing;
        internal float NarrowbandTotal = NoiseModel.Missing;
        internal float AirNoise = NoiseModel.Missing;
        internal float AirNoiseAttenuated = NoiseModel.Missing;
        internal float Active = NoiseModel.Missing;
        internal float ActiveFreqKHz;
    }

    // 使用游戏声学接口只读计算目标噪声。
    internal static class NoiseModel
    {
        internal const float Missing = -1000f;
        private const float MissingThreshold = -900f;

        private static readonly MethodInfo CloneMethod = typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly MethodInfo AirNoiseMethod = typeof(Sonar).GetMethod("ComputeAirTargetNoiseDB", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        private static SonarEnvironmentParameters _cachedTonalEnvironment;
        private static SonarEnvironmentParameters _cachedEnvironmentSource;

        // 计算空中、水面或水下目标的被动噪声及主动声源级。
        internal static NoiseLevels Compute(ObjectBase target)
        {
            NoiseLevels result = new NoiseLevels();
            if (target.IsAirUnit)
            {
                ComputeAir(target, result);
            }
            else if (target is Vessel || target is Submarine)
            {
                ComputeVessel(target, result);
            }
            float active;
            float frequency;
            if (TryGetActivePing(target, out active, out frequency))
            {
                result.ActiveOn = true;
                if (IsUsable(active))
                {
                    result.Active = active;
                    result.ActiveFreqKHz = frequency;
                }
            }
            return result;
        }

        // 计算低空目标的通用噪声及衰减值。
        private static void ComputeAir(ObjectBase target, NoiseLevels result)
        {
            result.IsAir = true;
            float altitudeFeet = target.transform.position.y * 220.47266f;
            result.HasPassive = altitudeFeet <= 500f;
            if (!result.HasPassive) return;
            float noise = ComputeAirTargetNoise(target);
            if (!IsUsable(noise)) return;
            result.AirNoise = noise;
            result.AirNoiseAttenuated = noise - (26f + altitudeFeet * 0.08f);
        }

        // 计算舰船或潜艇的宽带和窄带噪声。
        private static void ComputeVessel(ObjectBase target, NoiseLevels result)
        {
            float speed = Mathf.Abs(target._velocityInKnots);
            SensorData sensorData = target._sensorData;
            result.HasPassive = true;
            if (sensorData == null || sensorData._baseNoise < 0f) return;
            SonarEnvironmentParameters environment = Globals._sonarEnvironmentParameters;
            bool environmentUsable = IsEnvUsable(environment);
            float cavitationOnset = target.CavitationOnsetKts();
            float cavitation = target._cavitationIntensity;
            PowerSystem power = target._powerSystemInUse;
            float additionalNoise = power != null ? power.AdditionalNoise : 0f;
            float total = SonarAcoustics.BroadbandTargetSLDB(sensorData, speed, additionalNoise, cavitation,
                0f, Missing, SonarParameters.SonarFrequency.LF, cavitationOnset);
            if (IsUsable(total))
            {
                result.BroadbandTotal = total;
                float[] bands = new float[6];
                for (int i = 0; i < bands.Length; i++)
                {
                    float value = SonarAcoustics.BroadbandBandSLDB(total, i,
                        environmentUsable ? sensorData : null, speed, cavitation, cavitationOnset,
                        environmentUsable ? environment : null);
                    bands[i] = IsUsable(value) ? value : Missing;
                }
                for (int i = 0; i < 3; i++) result.Bands[i] = CombineBands(bands[i * 2], bands[i * 2 + 1]);
            }
            if (environmentUsable)
                ComputeTonals(target, sensorData, speed, cavitationOnset, additionalNoise, power, environment, result);
        }

        // 合并相邻的两个声学子带。
        private static float CombineBands(float first, float second)
        {
            if (!IsUsable(first)) return IsUsable(second) ? second : Missing;
            if (!IsUsable(second)) return first;
            return SonarAcoustics.LogAddDB(first, second);
        }

        // 调用游戏方法取得空中目标噪声。
        private static float ComputeAirTargetNoise(ObjectBase target)
        {
            float value = (float)AirNoiseMethod.Invoke(null, new object[] { target });
            return value >= 0f ? value : Missing;
        }

        // 计算螺旋桨、机械和齿轮谱线族。
        private static void ComputeTonals(ObjectBase target, SensorData sensorData, float speed, float cavitationOnset,
            float additionalNoise, PowerSystem power, SonarEnvironmentParameters environment, NoiseLevels result)
        {
            SonarEnvironmentParameters tonalEnvironment = GetTonalEnv(environment);
            float propellerSpeed = GetPropellerSpeed(target, speed);
            float propellerFamily = Missing;
            if (propellerSpeed > 0f)
            {
                float propellerLevel = SonarAcoustics.PropellerNarrowbandSL(sensorData, propellerSpeed, cavitationOnset);
                if (IsUsable(propellerLevel))
                    propellerFamily = TonalFamily(SonarAcoustics.PropellerFreqKHz(sensorData._bladesCount, propellerSpeed),
                        propellerLevel, SonarAcoustics.PropellerHarmonics, tonalEnvironment._tonalHarmonicRolloffDB, 0f, tonalEnvironment);
            }

            float machineryFamily = Missing;
            float machineryBase = SonarAcoustics.PowerScaledBaseNoise(sensorData._baseNoise, speed, sensorData._machineryRaftingGeneration);
            float machineryLevel = SonarAcoustics.MachineryNarrowbandSL(sensorData, machineryBase, additionalNoise, tonalEnvironment);
            float machineryFrequency = SonarAcoustics.MachineryFreqKHz(sensorData._electricFrequency);
            float secondHarmonic = tonalEnvironment._machinerySecondHarmonicDB;
            BaseSystem.PowerplantType plant = power != null ? power.Type : sensorData._mainPlant;
            if (plant == BaseSystem.PowerplantType.Diesel)
            {
                machineryFrequency = tonalEnvironment._dieselFiringFreqHz / 1000f;
                machineryLevel += SonarAcoustics.MachineryRaftingLineDeficitDB(sensorData._machineryRaftingGeneration, tonalEnvironment);
                secondHarmonic = 0f;
            }
            else if (plant == BaseSystem.PowerplantType.Electric || plant == BaseSystem.PowerplantType.AIP)
            {
                machineryLevel -= tonalEnvironment._electricDriveGridLineDeficitDB;
            }
            if (IsUsable(machineryLevel))
                machineryFamily = TonalFamily(machineryFrequency, machineryLevel, SonarAcoustics.MachineryHarmonics(machineryFrequency),
                    tonalEnvironment._machineryHarmonicRolloffDB, secondHarmonic, tonalEnvironment);

            float gearFamily = Missing;
            if (SonarAcoustics.HasGearedDrive(plant, sensorData))
            {
                float gearLevel = SonarAcoustics.GearToneSL(sensorData, propellerSpeed, tonalEnvironment);
                if (IsUsable(gearLevel))
                    gearFamily = TonalFamily(SonarAcoustics.GearMeshFreqKHz(propellerSpeed, tonalEnvironment), gearLevel,
                        SonarAcoustics.GearHarmonics, tonalEnvironment._tonalHarmonicRolloffDB, 0f, tonalEnvironment);
            }

            result.Propeller = propellerFamily;
            result.Machinery = machineryFamily;
            result.Gear = gearFamily;
            result.NarrowbandTotal = CombineTonals(propellerFamily, machineryFamily, gearFamily, tonalEnvironment._tonalCombineFactor);
        }

        // 计算一个谱线族的有效声源级。
        private static float TonalFamily(float fundamental, float level, int harmonics, float rolloff,
            float secondHarmonic, SonarEnvironmentParameters environment)
        {
            float frequency;
            float effective;
            return SonarAcoustics.TonalFamilyLine(fundamental, level, harmonics, rolloff, secondHarmonic, 0f, 0f,
                environment, out frequency, out effective) && IsUsable(effective) ? effective : Missing;
        }

        // 按游戏合成系数合并三个窄带谱线族。
        private static float CombineTonals(float propeller, float machinery, float gear, float factor)
        {
            float total = Missing;
            bool hasValue = false;
            if (IsUsable(propeller))
            {
                total = propeller;
                hasValue = true;
            }
            if (IsUsable(machinery))
            {
                total = hasValue ? SonarAcoustics.CombineTonalSE(total, machinery, factor) : machinery;
                hasValue = true;
            }
            if (IsUsable(gear))
            {
                total = hasValue ? SonarAcoustics.CombineTonalSE(total, gear, factor) : gear;
                hasValue = true;
            }
            return hasValue && IsUsable(total) ? total : Missing;
        }

        // 潜艇存在速度指令时取实际与需求速度的较小值。
        private static float GetPropellerSpeed(ObjectBase target, float speed)
        {
            if (target is Submarine && target.SpeedCommand.Value != null)
            {
                float demanded = Mathf.Abs(target.SpeedCommand.Value.GetDemandedSpeedInKnots(target));
                if (demanded < speed) speed = demanded;
            }
            return speed;
        }

        // 选择当前开启且输出功率最大的主动声呐。
        private static bool TryGetActivePing(ObjectBase target, out float power, out float frequency)
        {
            power = Missing;
            frequency = 0f;
            if (!target.isUnit() || !target.IsActiveSonarsOn.Value) return false;
            ObjectBaseParameters parameters = target._obp;
            if (parameters == null) return true;
            float bestPower = 0f;
            float bestFrequency = 0f;
            for (int i = 0; i < parameters._activeSonarSystems.Count; i++)
                ConsiderActiveSystem(parameters._activeSonarSystems[i], false, ref bestPower, ref bestFrequency);
            for (int i = 0; i < parameters._towedSonarSystems.Count; i++)
                ConsiderActiveSystem(parameters._towedSonarSystems[i], true, ref bestPower, ref bestFrequency);
            if (bestPower > 0f)
            {
                power = bestPower;
                frequency = bestFrequency;
            }
            return true;
        }

        // 将一部开启的主动声呐纳入最大功率选择。
        private static void ConsiderActiveSystem(SensorSystemSonar system, bool requireActiveCapable,
            ref float bestPower, ref float bestFrequency)
        {
            if (system == null || (requireActiveCapable && !system.IsActiveSensor)) return;
            Sonar sonar = system._sonar;
            if (sonar == null || !sonar.IsActive.Value || sonar._sp == null) return;
            float power = sonar._sp._outputPower;
            if (power > bestPower)
            {
                bestPower = power;
                bestFrequency = ActiveFrequencyKHz(sonar._sp);
            }
        }

        // 按主动声呐参数确定显示频率。
        private static float ActiveFrequencyKHz(SonarParameters parameters)
        {
            bool secondary = parameters._secondaryActiveFrequency != SonarParameters.SonarFrequency.Undefined;
            if (secondary && parameters._secondaryActiveFrequencyKHz > 0f)
                return parameters._secondaryActiveFrequencyKHz;
            SonarParameters.SonarFrequency band = secondary
                ? parameters._secondaryActiveFrequency
                : (parameters._frequency == SonarParameters.SonarFrequency.LF
                    ? SonarParameters.SonarFrequency.MF : parameters._frequency);
            return SonarAcoustics.BandToFreqKHz(band);
        }

        // 检查窄带计算所需的环境参数。
        private static bool IsEnvUsable(SonarEnvironmentParameters environment)
        {
            return environment._machineryKneeHz > 0f
                && environment._raftingKneeFactor > 0f
                && environment._flowKneeHz > 0f
                && environment._cavitationPeakOnsetKHz > 0f
                && environment._cavitationPeakHeavyKHz > 0f
                && environment._tonalCombineFactor > 0f;
        }

        // 按环境实例缓存清除甚低频斜率的克隆。
        private static SonarEnvironmentParameters GetTonalEnv(SonarEnvironmentParameters environment)
        {
            if (ReferenceEquals(_cachedEnvironmentSource, environment)) return _cachedTonalEnvironment;
            SonarEnvironmentParameters copy = (SonarEnvironmentParameters)CloneMethod.Invoke(environment, null);
            copy._vlfNoiseSlopeDBPerDecade = 0f;
            _cachedEnvironmentSource = environment;
            _cachedTonalEnvironment = copy;
            return copy;
        }

        // 判断声学数值是否可以显示。
        internal static bool IsUsable(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value) && value > MissingThreshold;
        }
    }

    // 使用游戏词条和固定格式生成噪声文本块。
    internal static class NoiseLabelText
    {
        private const string MissingText = "-";

        // 生成一个目标的完整噪声详情。
        internal static string Build(NoiseLevels levels)
        {
            string separator = UseEnglish() ? ": " : "：";
            string broadband = TermFromTemplate("BottomRow", "AcousticBroadband", "Broadband") + separator;
            string narrowband = TermFromTemplate("BottomRow", "AcousticNarrowband", "Narrowband") + separator;
            string airNoise = TermFromTemplate("MiniMap", "PassiveSonarContact", "Noise") + separator;
            string active = GameTerm("UnitReference", "FactActive", "Active") + separator;
            StringBuilder text = new StringBuilder(96);
            if (levels.IsAir)
            {
                if (levels.HasPassive)
                    text.Append(airNoise).Append(FormatDb(levels.AirNoise)).Append(" (")
                        .Append(FormatValue(levels.AirNoiseAttenuated)).Append(')');
            }
            else
            {
                text.Append(broadband).Append(FormatDb(levels.BroadbandTotal)).Append(" (");
                for (int i = 0; i < 3; i++)
                {
                    if (i > 0) text.Append('/');
                    text.Append(FormatValue(levels.Bands[i]));
                }
                text.Append(")\n").Append(narrowband).Append(FormatDb(levels.NarrowbandTotal)).Append(" (")
                    .Append(FormatValue(levels.Propeller)).Append('/').Append(FormatValue(levels.Machinery)).Append('/')
                    .Append(FormatValue(levels.Gear)).Append(')');
            }
            if (levels.ActiveOn)
            {
                if (text.Length > 0) text.Append('\n');
                text.Append(active);
                if (NoiseModel.IsUsable(levels.Active))
                {
                    text.Append(FormatDb(levels.Active));
                    if (levels.ActiveFreqKHz > 0f)
                        text.Append(" @ ").Append(FormatFrequency(levels.ActiveFreqKHz)).Append(" kHz");
                }
                else text.Append(MissingText);
            }
            return text.ToString();
        }

        // 仅中文游戏语言使用全角冒号。
        private static bool UseEnglish()
        {
            if (!Singleton<LanguageResourceHandler>.InstanceExists(false)) return true;
            LanguageResourceHandler handler = Singleton<LanguageResourceHandler>.Instance;
            string language = handler != null ? handler.Language : null;
            return !string.Equals(language, "cn", StringComparison.OrdinalIgnoreCase);
        }

        // 读取本地化词条并在缺失时使用英文回退。
        private static string GameTerm(string section, string key, string fallback)
        {
            if (!Singleton<LanguageResourceHandler>.InstanceExists(false)) return fallback;
            LanguageResourceHandler handler = Singleton<LanguageResourceHandler>.Instance;
            if (handler == null) return fallback;
            string value = handler.getText(section, key, false, false);
            return string.IsNullOrEmpty(value) || value == key ? fallback : value;
        }

        // 从游戏模板提取冒号前的术语。
        private static string TermFromTemplate(string section, string key, string fallback)
        {
            string value = GameTerm(section, key, fallback);
            int separator = value.IndexOfAny(new char[] { ':', '：' });
            return separator > 0 ? value.Substring(0, separator).Trim() : value.Trim();
        }

        // 格式化分贝值。
        private static string FormatDb(float value)
        {
            return NoiseModel.IsUsable(value) ? FormatValue(value) + " dB" : MissingText;
        }

        // 格式化整数值或缺失标记。
        private static string FormatValue(float value)
        {
            return NoiseModel.IsUsable(value) ? value.ToString("F0", CultureInfo.InvariantCulture) : MissingText;
        }

        // 格式化主动声呐频率。
        private static string FormatFrequency(float value)
        {
            return value.ToString("0.###", CultureInfo.InvariantCulture);
        }
    }

    // 收集五类范围环及其只读游戏参数。
    internal sealed class RingCollector
    {
        private readonly MapBase _map;
        private readonly List<TargetCenter> _targets = new List<TargetCenter>();
        private readonly List<Ring> _visual = new List<Ring>();
        private readonly List<Ring> _air = new List<Ring>();
        private readonly List<Ring> _surface = new List<Ring>();
        private readonly List<Ring> _sonar = new List<Ring>();
        private readonly List<Ring> _sam = new List<Ring>();
        private float _weather;
        private float _sun;
        private float _moon;
        private bool _hasSky;

        internal RingCollector(MapBase map)
        {
            _map = map;
        }

        // 按当前模式和选中状态收集本 Tick 的全部范围环。
        internal void Collect(List<Ring> rings)
        {
            SceneMapViewModel map;
            if (!GameAccess.TryResolveMap(_map, out map))
            {
                Reset();
                return;
            }
            _weather = GameEnvironment.VisualWeatherFactor();
            _hasSky = GameEnvironment.ReadSky(out _sun, out _moon);
            OverlaySettings settings = SAOverlayPlugin.Settings;
            RingMode visualMode = settings.VisualMode;
            RingMode airMode = settings.AirRadarMode;
            RingMode surfaceMode = settings.SurfaceRadarMode;
            RingMode sonarMode = settings.PassiveSonarMode;
            RingMode samMode = settings.SamMode;
            bool anyAll = visualMode == RingMode.All || airMode == RingMode.All
                || surfaceMode == RingMode.All || sonarMode == RingMode.All || samMode == RingMode.All;
            _targets.Clear();
            if (anyAll) CollectAllTargets(map);
            ObjectBase selectedTarget = null;
            GeoPosition selectedCenter = default(GeoPosition);
            bool anyRingEnabled = visualMode != RingMode.Off || airMode != RingMode.Off
                || surfaceMode != RingMode.Off || sonarMode != RingMode.Off || samMode != RingMode.Off;
            bool hasSelected = anyRingEnabled && TryGetSelected(map, out selectedTarget, out selectedCenter);
            ClearRingBuckets();
            bool selectedCollected = false;
            if (anyAll)
            {
                for (int i = 0; i < _targets.Count; i++)
                {
                    TargetCenter entry = _targets[i];
                    bool selected = hasSelected && entry.Target == selectedTarget;
                    if (selected) selectedCollected = true;
                    AddTargetRings(entry.Target, entry.Center, Wanted(visualMode, selected), Wanted(airMode, selected),
                        Wanted(surfaceMode, selected), Wanted(sonarMode, selected), Wanted(samMode, selected), selected);
                }
            }
            if (hasSelected && !selectedCollected)
            {
                AddTargetRings(selectedTarget, selectedCenter,
                    visualMode == RingMode.Selected, airMode == RingMode.Selected,
                    surfaceMode == RingMode.Selected, sonarMode == RingMode.Selected,
                    samMode == RingMode.Selected, true);
            }
            rings.AddRange(_visual);
            rings.AddRange(_sonar);
            rings.AddRange(_air);
            rings.AddRange(_surface);
            rings.AddRange(_sam);
        }

        // 清除视图销毁前持有的全部收集数据。
        internal void Reset()
        {
            _targets.Clear();
            ClearRingBuckets();
        }

        // 清空各类别的临时环列表。
        private void ClearRingBuckets()
        {
            _visual.Clear();
            _air.Clear();
            _surface.Clear();
            _sonar.Clear();
            _sam.Clear();
        }

        // 收集 All 模式下可显示的友方和已识别敌方单位。
        private void CollectAllTargets(SceneMapViewModel map)
        {
            if (map.MapKnownUnits == null) return;
            foreach (MapUnitViewModel view in map.MapKnownUnits.AllUnits)
            {
                if (view == null || view.Unit == null) continue;
                Vehicle vehicle = view.Unit;
                if (!IsDrawableUnit(vehicle)) continue;
                ObjectBase target = vehicle.BaseObject;
                GeoPosition center;
                if (!TryGetCenter(vehicle, target, out center)) continue;
                TargetCenter entry;
                entry.Target = target;
                entry.Center = center;
                _targets.Add(entry);
            }
        }

        // 取得当前选中单位及用于绘制的真实位置。
        private static bool TryGetSelected(SceneMapViewModel map, out ObjectBase target, out GeoPosition center)
        {
            target = null;
            center = default(GeoPosition);
            ISelectableObject selection;
            if (!GameAccess.TryGetSelection(map, out selection)) return false;
            Vehicle vehicle = selection as Vehicle;
            if (vehicle == null)
            {
                ObjectBase own = selection as ObjectBase;
                if (own == null || !own.isUnit() || own.IsDestroyed) return false;
                if (!own.IsPlayerObject && own._taskforce != Globals._playerTaskforce) return false;
                target = own;
                center = own.Position.Value;
                return true;
            }
            if (!IsDrawableUnit(vehicle)) return false;
            ObjectBase unit = vehicle.BaseObject;
            if (!TryGetCenter(vehicle, unit, out center)) return false;
            target = unit;
            return true;
        }

        // 按显示关系决定目标是否可绘制并返回真实位置。
        private static bool TryGetCenter(Vehicle vehicle, ObjectBase target, out GeoPosition center)
        {
            center = default(GeoPosition);
            bool own = target.IsPlayerObject
                || (Globals._playerTaskforce != null && vehicle.UnitTaskforce.Value == Globals._playerTaskforce);
            RelationsState relation = own ? RelationsState.Friendly : vehicle.CurrentRelationship();
            if (relation == RelationsState.Friendly)
            {
                center = target.Position.Value;
                return true;
            }
            if (relation != RelationsState.Hostile || !vehicle.Identified.Value) return false;
            center = target.Position.Value;
            return true;
        }

        // 判断接触对象是否为可绘制的存活单位。
        private static bool IsDrawableUnit(Vehicle vehicle)
        {
            ObjectBase target = vehicle.BaseObject;
            return target != null && !target.IsDestroyed && target.isUnit() && !vehicle.IsDormant.Value && !IsDecoyOrMine(target);
        }

        // 判断一个模式对当前目标是否需要绘制。
        private static bool Wanted(RingMode mode, bool selected)
        {
            return mode == RingMode.All || (mode == RingMode.Selected && selected);
        }

        // 遍历一个目标的传感器和弹药并写入各类别环。
        private void AddTargetRings(ObjectBase target, GeoPosition center, bool visualNeeded,
            bool airNeeded, bool surfaceNeeded, bool sonarNeeded, bool samNeeded, bool selected)
        {
            int visualStart = _visual.Count;
            int airStart = _air.Count;
            int surfaceStart = _surface.Count;
            int sonarStart = _sonar.Count;
            int samStart = _sam.Count;
            ObjectBaseParameters parameters = target._obp;
            if (parameters == null) return;
            SensorSystemVisual bestVisual = null;
            SensorSystemRadar bestAir = null;
            SensorSystemRadar bestSurface = null;
            float bestVisualNm = 0f;
            float bestAirNm = 0f;
            float bestSurfaceNm = 0f;
            for (int i = 0; i < parameters._sensorSystems.Count; i++)
            {
                SensorSystem system = parameters._sensorSystems[i];
                if (visualNeeded) ConsiderVisual(system, target, ref bestVisual, ref bestVisualNm);
                if (airNeeded || surfaceNeeded)
                    ConsiderRadar(system, airNeeded, surfaceNeeded, ref bestAir, ref bestAirNm, ref bestSurface, ref bestSurfaceNm);
                if (sonarNeeded)
                {
                    SensorSystemSonar sonar = system as SensorSystemSonar;
                    if (sonar != null) AddSonarRing(sonar, target, center);
                }
            }
            if (bestVisual != null)
            {
                Ring ring = new Ring(RingKind.Visual, center, bestVisualNm);
                ring.Enabled = true;
                _visual.Add(ring);
            }
            if (bestAir != null)
            {
                bool sector;
                float start;
                float span;
                GetRadarSector(bestAir, target, out sector, out start, out span);
                float[] radii = new float[]
                {
                    RangeNm(bestAir, 0.5f, false),
                    bestAirNm,
                    RangeNm(bestAir, 200f, false)
                };
                int outer = -1;
                for (int i = 0; i < radii.Length; i++)
                    if (radii[i] > 0f && (outer < 0 || radii[i] >= radii[outer])) outer = i;
                float[] edges = BuildSectorEdges(radii, outer, sector);
                AddRadarRing(bestAir, center, radii[2], "R200", RingKind.AirRadar, sector, start, span, edges, outer == 2);
                AddRadarRing(bestAir, center, radii[1], "R10", RingKind.AirRadar, sector, start, span, edges, outer == 1);
                AddRadarRing(bestAir, center, radii[0], "R0.5", RingKind.AirRadar, sector, start, span, edges, outer == 0);
            }
            if (bestSurface != null)
            {
                bool sector;
                float start;
                float span;
                GetRadarSector(bestSurface, target, out sector, out start, out span);
                float[] edges = sector ? new float[] { bestSurfaceNm } : null;
                AddRadarRing(bestSurface, center, bestSurfaceNm, "R1000", RingKind.SurfaceRadar, sector, start, span, edges, sector);
            }
            if (samNeeded) AddSamRing(target, center);
            if (selected)
            {
                MarkSelected(_visual, visualStart);
                MarkSelected(_air, airStart);
                MarkSelected(_surface, surfaceStart);
                MarkSelected(_sonar, sonarStart);
                MarkSelected(_sam, samStart);
            }
        }

        // 按对海/对地参考距离选择一部可工作的视觉或红外传感器。
        private void ConsiderVisual(SensorSystem system, ObjectBase target,
            ref SensorSystemVisual best, ref float bestNm)
        {
            SensorSystemVisual visual = system as SensorSystemVisual;
            if (visual == null || visual.Inoperable.Value) return;
            float distance = OverlayConstants.SemiLargeVisualNm * OverlayConstants.UnitsPerNm * _weather;
            if (visual._systemType != BaseSystem.SystemType.SensorInfrared)
                distance *= VisualLightFactor(visual._nightVisionLevel);
            distance *= visual._maxRangeMultiplier;
            distance *= GameEnvironment.VisualCloudFactor(target.transform.position.y);
            float horizon = RadarCalculator.getRadarHorizon(visual.SensorPosition.y, OverlayConstants.TargetHeight, true, 0f);
            distance = target.IsAirUnit && visual.SensorPosition.y > OverlayConstants.TargetHeight
                ? distance * visual._lookDownMultiplier : Mathf.Min(distance, horizon);
            float nm = distance / OverlayConstants.UnitsPerNm;
            if (nm > bestNm)
            {
                best = visual;
                bestNm = nm;
            }
        }

        // 按参考 RCS 的实际距离选择对空和对面搜索雷达。
        private static void ConsiderRadar(SensorSystem system, bool airNeeded, bool surfaceNeeded,
            ref SensorSystemRadar bestAir, ref float bestAirNm,
            ref SensorSystemRadar bestSurface, ref float bestSurfaceNm)
        {
            SensorSystemRadar radar = system as SensorSystemRadar;
            if (radar == null || radar.Inoperable.Value
                || (radar._type != SensorSystemRadar.RadarType.Search && radar._type != SensorSystemRadar.RadarType.DirectedSearch)
                || radar._radar == null || radar._radar._rp == null) return;
            RadarParameters parameters = radar._radar._rp;
            if (airNeeded && (parameters._role == RadarParameters.Role.Air || parameters._role == RadarParameters.Role.SurfaceAndAir))
            {
                float nm = RangeNm(radar, OverlayConstants.AirSelectRcs, false);
                if (nm > bestAirNm && !float.IsInfinity(nm))
                {
                    bestAir = radar;
                    bestAirNm = nm;
                }
            }
            if (surfaceNeeded && (parameters._role == RadarParameters.Role.Surface || parameters._role == RadarParameters.Role.SurfaceAndAir))
            {
                float nm = RangeNm(radar, OverlayConstants.SurfaceSelectRcs, true);
                if (nm > bestSurfaceNm && !float.IsInfinity(nm))
                {
                    bestSurface = radar;
                    bestSurfaceNm = nm;
                }
            }
        }

        // 将本次新增的环标为选中目标。
        private static void MarkSelected(List<Ring> rings, int start)
        {
            for (int i = start; i < rings.Count; i++) rings[i].Selected = true;
        }

        // 为一部可工作的被动声呐生成参考环。
        private void AddSonarRing(SensorSystemSonar sonar, ObjectBase target, GeoPosition center)
        {
            if (sonar._sonar == null || sonar.Inoperable.Value) return;
            SonarParameters parameters = sonar._sonar._sp;
            if (parameters != null && (parameters._isActiveOnly || parameters._isActiveIntercept)) return;
            float nm = WeightedSonarNm(sonar, target);
            if (nm <= 0f) return;
            bool retracted = sonar._parentTowedSystem != null
                && sonar._parentTowedSystem.TowedSystemState == TowedSystem.SystemState.SystemRetracted;
            bool hull = !sonar.IsTowedSensor && !sonar.IsVDS;
            bool sector;
            float start;
            float span;
            GetSonarSector(sonar, target, out sector, out start, out span);
            Ring ring = new Ring(RingKind.PassiveSonar, hull ? center : new GeoPosition(sonar.SensorPosition), nm);
            ring.Enabled = sonar.IsOn.Value && !retracted;
            ring.Label = SystemNameCache.Get(sonar) + " " + RoundDistance(nm) + "nm";
            ring.Sector = sector;
            ring.SectorEdgesNm = sector ? new float[] { nm } : null;
            ring.DrawSectorEdges = sector;
            ring.StartBearing = start;
            ring.Span = span;
            _sonar.Add(ring);
        }

        // 计算光照和夜视共同作用的视觉系数。
        private float VisualLightFactor(float nightVision)
        {
            if (!_hasSky) return 1f;
            float light = (_sun < 0.025f ? 0.09f : _sun) + _moon;
            if (_sun < 0.1f) light += nightVision;
            else if (_sun < 0.25f) light += nightVision * 0.5f;
            else if (_sun < 0.5f) light += nightVision / 3f;
            return Mathf.Min(light, 1f);
        }

        // 返回定向搜索雷达的可见扇区。
        private static void GetRadarSector(SensorSystemRadar radar, ObjectBase target,
            out bool sector, out float start, out float span)
        {
            sector = false;
            start = 0f;
            span = 0f;
            if (radar._type != SensorSystemRadar.RadarType.DirectedSearch) return;
            UnityEngine.Vector2 arc = radar._horizontalViewArc;
            span = arc.y - arc.x;
            if (span <= 0f) span += 360f;
            if (span <= 0f || span >= 359.99f) return;
            UnityEngine.Transform mount = radar._mountObject != null ? radar._mountObject.transform : target.transform;
            start = NormalizeBearing(HeadingOf(mount) + arc.x);
            sector = true;
        }

        // 使用雷达方程计算参考 RCS 的距离。
        private static float RangeNm(SensorSystemRadar radar, float rcs, bool surface)
        {
            RadarParameters parameters = radar._radar._rp;
            double fourPi = 12.566370614359172;
            double fourPiCubed = fourPi * fourPi * fourPi;
            double denominator = Globals.RcsValues._minDetectableReturnPowerRadar * 1000.0 * fourPiCubed;
            double numerator = (double)(parameters._peakPower * 1000f * parameters._gainFactor * parameters._gainFactor
                * parameters._waveLength * parameters._waveLength * rcs);
            float meters = (float)Math.Pow(numerator / denominator, 0.25);
            if (surface) meters *= 0.85f;
            float units = Mathf.Min(meters * 0.014880953f, parameters._maxRange);
            if (surface)
                units = Mathf.Min(units, RadarCalculator.getRadarHorizon(radar.SensorPosition.y, OverlayConstants.TargetHeight, false, 0f));
            return units / OverlayConstants.UnitsPerNm;
        }

        // 返回游戏内置加权被动声呐参考距离。
        private static float WeightedSonarNm(SensorSystemSonar sonar, ObjectBase target)
        {
            if (target._sensorData == null) return 0f;
            float speed = Mathf.Abs(target._velocityInKnots);
            bool submarine = target._type == ObjectBase.ObjectType.Submarine;
            PointValueSensorScorer.PassiveSonarRanges ranges = PointValueSensorScorer.EstimatePassiveSonarRanges(
                sonar._systemName, target._sensorData, speed, submarine);
            return ranges.Weighted;
        }

        // 选择最大射程的 AAW 导弹并生成一个整环。
        private void AddSamRing(ObjectBase target, GeoPosition center)
        {
            Ammunition best = null;
            float bestNm = 0f;
            foreach (KeyValuePair<string, int> pair in target.AmmunitionAmountDictionary)
            {
                if (pair.Value < 1) continue;
                Ammunition ammunition;
                if (!target.AmmunitionNameToAmmunitionDictionary.TryGetValue(pair.Key, out ammunition)
                    || ammunition == null || ammunition._ap == null) continue;
                AmmunitionParameters parameters = ammunition._ap;
                if (parameters._type != Ammunition.Type.Missile
                    || (parameters._targetType != Ammunition.Target.AAW && parameters._secondaryTargetType != Ammunition.Target.AAW)) continue;
                float nm = parameters._launchRangesInUnity.y / OverlayConstants.UnitsPerNm;
                if (nm <= 0f || nm <= bestNm) continue;
                best = ammunition;
                bestNm = nm;
            }
            if (best == null) return;
            string name = best._ap._displayedName;
            if (string.IsNullOrEmpty(name)) name = best._ap._ammunitionFileName;
            Ring ring = new Ring(RingKind.Sam, center, bestNm);
            ring.Enabled = true;
            ring.Label = name + " " + RoundDistance(bestNm) + "nm";
            _sam.Add(ring);
        }

        // 返回舰壳声呐扣除自身盲区后的可见扇区。
        private static void GetSonarSector(SensorSystemSonar sonar, ObjectBase target,
            out bool sector, out float start, out float span)
        {
            sector = false;
            start = 0f;
            span = 0f;
            SonarParameters parameters = sonar._sonar._sp;
            if (parameters == null || sonar.IsTowedSensor || sonar.IsVDS) return;
            UnityEngine.Vector2 baffles = parameters._baffles;
            if (baffles == UnityEngine.Vector2.zero) return;
            float visible = (baffles.x - baffles.y) % 360f;
            if (visible <= 0f) visible += 360f;
            if (visible >= 360f) return;
            start = NormalizeBearing(HeadingOf(target.transform) + baffles.y);
            span = visible;
            sector = true;
        }

        // 返回挂载点的水平朝向角。
        private static float HeadingOf(UnityEngine.Transform mount)
        {
            UnityEngine.Vector3 forward = mount.forward;
            return Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
        }

        // 将角度规范化到整周范围。
        private static float NormalizeBearing(float value)
        {
            value %= 360f;
            return value < 0f ? value + 360f : value;
        }

        // 添加一个带参考 RCS 后缀的雷达环。
        private void AddRadarRing(SensorSystemRadar radar, GeoPosition center, float nm, string rcsCode,
            RingKind kind, bool sector, float start, float span, float[] sectorEdgesNm, bool drawSectorEdges)
        {
            if (nm <= 0f) return;
            Ring ring = new Ring(kind, center, nm);
            ring.Enabled = radar.IsOn.Value;
            ring.Label = SystemNameCache.Get(radar) + " " + RoundDistance(nm) + "nm " + rcsCode;
            ring.Sector = sector;
            ring.SectorEdgesNm = sectorEdgesNm;
            ring.DrawSectorEdges = drawSectorEdges;
            ring.StartBearing = start;
            ring.Span = span;
            if (kind == RingKind.AirRadar) _air.Add(ring);
            else _surface.Add(ring);
        }

        // 返回同组扇区共用的径向边半径，只交给最外档绘制。
        private static float[] BuildSectorEdges(float[] radii, int outer, bool sector)
        {
            if (!sector || outer < 0) return null;
            float[] edges = new float[radii.Length];
            int count = 0;
            for (int i = 0; i < radii.Length; i++)
                if (radii[i] > 0f) edges[count++] = radii[i];
            if (count != edges.Length) Array.Resize(ref edges, count);
            Array.Sort(edges);
            return edges;
        }

        // 将距离按四舍五入转换为整数海里文本。
        private static string RoundDistance(float nm)
        {
            return ((int)Math.Round(nm, MidpointRounding.AwayFromZero)).ToString(CultureInfo.InvariantCulture);
        }

        // 判断目标是否为诱饵或水雷。
        private static bool IsDecoyOrMine(ObjectBase target)
        {
            ObjectBaseParameters parameters = target._obp;
            return parameters != null && (parameters._unitRoles.Contains(ObjectBaseParameters.UnitRoles.Deco)
                || parameters._unitRoles.Contains(ObjectBaseParameters.UnitRoles.SeaMine));
        }
    }

    // 定期重建航迹缓存并逐 Tick 过滤当前发现连线。
    internal sealed class LinkCollector
    {
        private static readonly Comparison<LineLink> LinkComparison = CompareLinks;

        private readonly MapBase _map;
        private readonly TrackAccess _trackAccess;
        private readonly List<LineLink> _cached = new List<LineLink>();
        private readonly List<LineLink> _visible = new List<LineLink>();
        private readonly Dictionary<Entity, ObjectBase> _sources = new Dictionary<Entity, ObjectBase>();
        private readonly Dictionary<LinkKey, LineLink> _relationships = new Dictionary<LinkKey, LineLink>();
        private double _nextRefresh;

        internal LinkCollector(MapBase map)
        {
            _map = map;
            _trackAccess = new TrackAccess();
        }

        internal List<LineLink> Links { get { return _visible; } }

        // 按当前模式、选择关系和刷新周期生成可见连线。
        internal void Collect()
        {
            _visible.Clear();
            RingMode mode = SAOverlayPlugin.Settings.SensorLineMode;
            if (mode == RingMode.Off)
            {
                _nextRefresh = 0.0;
                return;
            }
            SceneMapViewModel map;
            if (!GameAccess.TryResolveMap(_map, out map))
            {
                Reset();
                return;
            }
            double now = Time.realtimeSinceStartupAsDouble;
            if (now >= _nextRefresh)
            {
                try
                {
                    RefreshLinks();
                }
                finally
                {
                    _nextRefresh = now + 0.25;
                }
            }
            if (_cached.Count == 0) return;
            ObjectBase selected = null;
            bool hasSelection = GameAccess.TryGetSelectedObject(map, out selected);
            bool selectedIsPlayerUnit = hasSelection && Globals._playerTaskforce != null
                && selected._taskforce == Globals._playerTaskforce;
            for (int i = 0; i < _cached.Count; i++)
            {
                LineLink link = _cached[i];
                bool related = hasSelection && (selectedIsPlayerUnit ? link.Source == selected : link.Target == selected);
                if (mode == RingMode.Selected && !related) continue;
                link.Selected = related;
                _visible.Add(link);
            }
        }

        // 清除视图销毁前持有的航迹关系。
        internal void Reset()
        {
            _cached.Clear();
            _visible.Clear();
            _sources.Clear();
            _relationships.Clear();
            _nextRefresh = 0.0;
        }

        // 从玩家探测表重建唯一关系缓存并记录每次实际调用。
        private void RefreshLinks()
        {
            double started = Time.realtimeSinceStartupAsDouble;
            try
            {
                _cached.Clear();
                _sources.Clear();
                _relationships.Clear();
                Taskforce player = Globals._playerTaskforce;
                if (player == null || player.PlottingTable == null) return;
                Unity.Entities.World world = Unity.Entities.World.DefaultGameObjectInjectionWorld;
                if (world == null || !world.IsCreated) return;
                EntityManager manager = world.EntityManager;
                for (int i = 0; i < player._taskforceUnits.Count; i++)
                {
                    ObjectBase unit = player._taskforceUnits[i];
                    if (unit == null || unit.IsDestroyed || !unit.isUnit() || unit._type == ObjectBase.ObjectType.Biologic) continue;
                    if (unit._obp != null && unit._obp._unitRoles.Contains(ObjectBaseParameters.UnitRoles.LifeRaft)) continue;
                    _sources[unit.Entity] = unit;
                }
                IList<Vehicle> vehicles = player.PlottingTable.Vehicles;
                for (int i = 0; i < vehicles.Count; i++)
                {
                    Vehicle vehicle = vehicles[i];
                    if (vehicle == null || vehicle.BaseObject == null || vehicle.BaseObject.IsDestroyed
                        || vehicle.BaseObject._taskforce == player) continue;
                    ObjectBase contact = vehicle.BaseObject;
                    foreach (Entity entity in vehicle.CurrentTracks())
                    {
                        TrackComponent track;
                        if (!_trackAccess.TryGetTrack(ref manager, entity, out track)) continue;
                        LinkKind kind;
                        if (!TryMapSensor(track.SensorType, out kind)) continue;
                        ObjectBase source;
                        if (!_sources.TryGetValue(track.Source, out source)) continue;
                        LinkKey key;
                        key.Source = track.Source;
                        key.TargetId = vehicle.Id;
                        LineLink link;
                        if (!_relationships.TryGetValue(key, out link))
                        {
                            link = new LineLink();
                            link.Source = source;
                            link.Target = contact;
                            link.TargetVehicle = vehicle;
                            link.Kind = kind;
                            link.Air = contact.isAirTarget();
                            _relationships.Add(key, link);
                        }
                        else if (kind < link.Kind) link.Kind = kind;
                    }
                }
                _cached.AddRange(_relationships.Values);
                _cached.Sort(LinkComparison);
            }
            finally
            {
                double finished = Time.realtimeSinceStartupAsDouble;
                PerfMonitor.AddRefresh((finished - started) * 1000.0);
            }
        }

        // 保持类别、来源和目标的固定连线排序。
        private static int CompareLinks(LineLink first, LineLink second)
        {
            int result = ((int)second.Kind).CompareTo((int)first.Kind);
            if (result != 0) return result;
            result = first.Source.UniqueID.CompareTo(second.Source.UniqueID);
            return result != 0 ? result : first.Target.UniqueID.CompareTo(second.Target.UniqueID);
        }

        // 将游戏航迹传感器类型映射为连线类别。
        private static bool TryMapSensor(SensorSystem.SensorType type, out LinkKind kind)
        {
            switch (type)
            {
                case SensorSystem.SensorType.FCR: kind = LinkKind.FireControl; return true;
                case SensorSystem.SensorType.SearchRadar: kind = LinkKind.SearchRadar; return true;
                case SensorSystem.SensorType.ActiveSonar: kind = LinkKind.ActiveSonar; return true;
                case SensorSystem.SensorType.PassiveSonar:
                case SensorSystem.SensorType.ActiveIntercept: kind = LinkKind.PassiveSonar; return true;
                case SensorSystem.SensorType.Visual: kind = LinkKind.Visual; return true;
                case SensorSystem.SensorType.ESM: kind = LinkKind.Esm; return true;
                default: kind = LinkKind.Esm; return false;
            }
        }
    }

    // 集中持有画刷并缓存范围和连线的样式状态。
    internal sealed class OverlayPalette
    {
        private const int VisualStyleCode = 2;
        private const int RingStyleBase = 1;
        private const int RingColorShift = 1;
        private const int RingAirRadarColor = 0;
        private const int RingSurfaceRadarColor = 1;
        private const int RingPassiveSonarColor = 2;
        private const int RingSamColor = 3;
        private const int RingSelectedBit = 16;
        private const int RingEnabledBit = 32;
        private const int LinkSelectedBit = 64;
        private const int LinkAirBit = 128;

        private readonly SolidColorBrush _white = Brush(255, 255, 255, 255);
        private readonly SolidColorBrush _yellow = Brush(255, 255, 255, 0);
        private readonly SolidColorBrush _green = Brush(255, 0, 255, 0);
        private readonly SolidColorBrush _red = Brush(255, 255, 0, 0);
        private readonly SolidColorBrush _whiteDim = Brush(255, 191, 191, 191);
        private readonly SolidColorBrush _yellowDim = Brush(255, 191, 191, 64);
        private readonly SolidColorBrush _greenDim = Brush(255, 64, 191, 64);
        private readonly SolidColorBrush _redDim = Brush(255, 191, 64, 64);
        private readonly SolidColorBrush _visualFill = Brush(26, 255, 255, 255);
        private readonly SolidColorBrush _visualLine = Brush(255, 148, 154, 161);
        private readonly SolidColorBrush _visualLineDim = Brush(255, 138, 141, 144);
        private readonly SolidColorBrush _esmLine = Brush(255, 224, 128, 255);
        private readonly SolidColorBrush _esmLineDim = Brush(255, 176, 128, 191);

        internal SolidColorBrush DefaultLabelBrush { get { return _white; } }

        // 创建指定颜色的实色画刷。
        private static SolidColorBrush Brush(byte alpha, byte red, byte green, byte blue)
        {
            return new SolidColorBrush(Noesis.Color.FromArgb(alpha, red, green, blue));
        }

        // 仅在编码变化时更新范围路径样式。
        internal void ApplyRing(RingSlot slot, Ring ring)
        {
            int code;
            if (ring.Kind == RingKind.Visual) code = VisualStyleCode;
            else
            {
                int color = ring.Kind == RingKind.Sam ? RingSamColor
                    : ring.Kind == RingKind.PassiveSonar ? RingPassiveSonarColor
                    : ring.Kind == RingKind.SurfaceRadar ? RingSurfaceRadarColor : RingAirRadarColor;
                code = RingStyleBase | (color << RingColorShift)
                    | (ring.Selected ? RingSelectedBit : 0) | (ring.Enabled ? RingEnabledBit : 0);
            }
            if (slot.StyleCode == code) return;
            slot.StyleCode = code;
            bool visual = ring.Kind == RingKind.Visual;
            Path path = slot.Path;
            path.Fill = visual ? _visualFill : null;
            path.Stroke = RingBrush(ring);
            path.StrokeThickness = visual ? 0f : ring.Enabled ? 1f : 0.8f;
            path.StrokeDashArray = visual || ring.Kind == RingKind.Sam || ring.Enabled ? null : "15 10";
            path.Visibility = Visibility.Visible;
        }

        // 返回范围路径的类别画刷。
        private SolidColorBrush RingBrush(Ring ring)
        {
            if (ring.Kind == RingKind.Visual) return null;
            if (ring.Kind == RingKind.Sam) return ring.Selected ? _red : _redDim;
            if (ring.Kind == RingKind.PassiveSonar) return ring.Selected ? _green : _greenDim;
            if (ring.Kind == RingKind.SurfaceRadar) return ring.Selected ? _yellow : _yellowDim;
            return ring.Selected ? _white : _whiteDim;
        }

        // 返回与范围路径一致的不透明标签画刷。
        internal SolidColorBrush LabelBrush(Ring ring)
        {
            return RingBrush(ring) ?? _white;
        }

        // 仅在编码变化时更新连线路径样式。
        internal void ApplyLink(LinkSlot slot, LineLink link)
        {
            int code = (int)link.Kind | (link.Selected ? LinkSelectedBit : 0) | (link.Air ? LinkAirBit : 0);
            if (slot.StyleCode == code) return;
            slot.StyleCode = code;
            Path path = slot.Path;
            path.Stroke = LinkBrush(link);
            path.StrokeThickness = link.Selected ? 1f : 0.8f;
            path.StrokeDashArray = link.Kind == LinkKind.Esm ? "15 10" : null;
            path.Visibility = Visibility.Visible;
        }

        // 按传感器类别、目标类型和选中状态返回连线画刷。
        private SolidColorBrush LinkBrush(LineLink link)
        {
            switch (link.Kind)
            {
                case LinkKind.FireControl: return link.Selected ? _red : _redDim;
                case LinkKind.SearchRadar:
                    if (link.Air) return link.Selected ? _white : _whiteDim;
                    return link.Selected ? _yellow : _yellowDim;
                case LinkKind.ActiveSonar:
                case LinkKind.PassiveSonar: return link.Selected ? _green : _greenDim;
                case LinkKind.Visual: return link.Selected ? _visualLine : _visualLineDim;
                default: return link.Selected ? _esmLine : _esmLineDim;
            }
        }
    }

    // 管理地图路径、投影裁剪、标签位置和渲染槽复用。
    internal sealed class OverlayRenderer
    {
        private readonly MapBase _map;
        private readonly OverlayPalette _palette;
        private readonly MapControl.MapPanel _panel;
        private readonly Canvas _labels;
        private readonly List<RingSlot> _ringSlots = new List<RingSlot>();
        private readonly List<LinkSlot> _linkSlots = new List<LinkSlot>();
        private readonly List<GeoPosition> _locations = new List<GeoPosition>();
        private readonly List<Point> _points = new List<Point>();
        private readonly List<bool> _pointVisible = new List<bool>();
        private readonly List<Point> _polygon = new List<Point>();
        private readonly List<Point> _polygonScratch = new List<Point>();
        private readonly List<Point> _edgeStart = new List<Point>();
        private readonly List<Point> _edgeEnd = new List<Point>();
        private float _anchorX;
        private float _anchorY;
        private float _centerX;
        private float _centerY;
        private bool _anchorVisible;
        private float _clipLeft;
        private float _clipTop;
        private float _clipRight;
        private float _clipBottom;
        private bool _clipEnabled;

        // 创建叠加层并放在地图经纬网之后。
        internal OverlayRenderer(MapBase map)
        {
            _map = map;
            _palette = new OverlayPalette();
            _panel = new MapControl.MapPanel();
            _panel.IsHitTestVisible = false;
            MapControl.MapPanel.SetParentMap(_panel, map);
            _labels = new Canvas();
            _labels.IsHitTestVisible = false;
            _panel.Children.Add(_labels);
            _panel.Visibility = Visibility.Collapsed;
            int index = Math.Min(1, map.Children.Count);
            for (int i = 0; i < map.Children.Count; i++)
            {
                if (map.Children[i] is MapGraticule)
                {
                    index = i + 1;
                    break;
                }
            }
            map.Children.Insert(index, _panel);
        }

        // 显示图层并更新本帧扩展视口。
        internal void BeginFrame()
        {
            _panel.Visibility = Visibility.Visible;
            UpdateClipBounds();
        }

        // 折叠图层但保留渲染槽。
        internal void Hide()
        {
            _panel.Visibility = Visibility.Collapsed;
        }

        // 从地图移除叠加层并释放渲染槽。
        internal void Detach()
        {
            try
            {
                _map.Children.Remove(_panel);
            }
            finally
            {
                MapControl.MapPanel.SetParentMap(_panel, null);
                _panel.Children.Clear();
                _labels.Children.Clear();
                _ringSlots.Clear();
                _linkSlots.Clear();
            }
        }

        // 重建本帧连线路径并隐藏多余槽位。
        internal void RenderLinks(List<LineLink> links)
        {
            for (int i = 0; i < links.Count; i++)
            {
                LineLink link = links[i];
                if (link.Source.IsDestroyed || link.Target.IsDestroyed)
                {
                    if (i < _linkSlots.Count) CollapseLink(_linkSlots[i]);
                    continue;
                }
                LinkSlot slot = GetLinkSlot(i);
                StreamGeometry geometry = BuildLinkGeometry(link);
                if (geometry == null)
                {
                    CollapseLink(slot);
                    continue;
                }
                slot.Path.Data = geometry;
                _palette.ApplyLink(slot, link);
            }
            for (int i = links.Count; i < _linkSlots.Count; i++) CollapseLink(_linkSlots[i]);
        }

        // 折叠一个连线路径。
        private static void CollapseLink(LinkSlot slot)
        {
            if (slot.StyleCode == -1) return;
            slot.Path.Visibility = Visibility.Collapsed;
            slot.StyleCode = -1;
        }

        // 重建本帧范围路径和标签并隐藏多余槽位。
        internal void RenderRings(List<Ring> rings)
        {
            for (int i = 0; i < rings.Count; i++)
            {
                Ring ring = rings[i];
                RingSlot slot = GetRingSlot(i);
                StreamGeometry geometry = BuildGeometry(ring);
                if (geometry == null)
                {
                    CollapseRing(slot);
                    continue;
                }
                slot.Path.Data = geometry;
                _palette.ApplyRing(slot, ring);
                UpdateLabel(slot, ring);
            }
            for (int i = rings.Count; i < _ringSlots.Count; i++) CollapseRing(_ringSlots[i]);
        }

        // 折叠一个范围路径及其标签。
        private static void CollapseRing(RingSlot slot)
        {
            if (slot.StyleCode != -1)
            {
                slot.Path.Visibility = Visibility.Collapsed;
                slot.StyleCode = -1;
            }
            if (slot.Label != null) slot.Label.Visibility = Visibility.Collapsed;
        }

        // 返回指定范围槽并将新路径置于连线上方。
        private RingSlot GetRingSlot(int index)
        {
            while (_ringSlots.Count <= index)
            {
                RingSlot slot = new RingSlot();
                _ringSlots.Add(slot);
                _panel.Children.Insert(_linkSlots.Count + _ringSlots.Count - 1, slot.Path);
            }
            return _ringSlots[index];
        }

        // 返回指定连线槽并将新路径置于范围线下方。
        private LinkSlot GetLinkSlot(int index)
        {
            while (_linkSlots.Count <= index)
            {
                LinkSlot slot = new LinkSlot();
                _linkSlots.Add(slot);
                _panel.Children.Insert(_linkSlots.Count - 1, slot.Path);
            }
            return _linkSlots[index];
        }

        // 按投影矩阵计算屏幕半径并确定整圆采样数量。
        private int RingSamples(Ring ring)
        {
            ViewTransform view = _map.ViewTransform;
            MapProjection projection = _map.MapProjection;
            if (view == null || projection == null)
                throw new InvalidOperationException("ring sampling projection failed");
            Point center = view.MapToView(projection.LocationToMap(ring.Center));
            Point edge = view.MapToView(projection.LocationToMap(
                ring.Center.OffsetByDistanceOnHeadingUnity(ring.RadiusNm * 1.852f, 0f)));
            if (!IsFinite(center) || !IsFinite(edge))
                throw new InvalidOperationException("ring sampling projection failed");
            double x = (double)edge.X - center.X;
            double y = (double)edge.Y - center.Y;
            double radius = Math.Sqrt(x * x + y * y);
            return Mathf.Clamp((int)Math.Ceiling(Math.PI * Math.Sqrt(radius)), 16, 128);
        }

        // 将整圆或扇区投影为屏幕几何；环心位于视界背面时返回 null。
        private StreamGeometry BuildGeometry(Ring ring)
        {
            _locations.Clear();
            _points.Clear();
            _pointVisible.Clear();
            _anchorVisible = false;
            if (!(ring.RadiusNm > 0f) || float.IsInfinity(ring.RadiusNm))
                throw new InvalidOperationException("ring radius must be positive and finite");
            int samples = RingSamples(ring);
            Point center;
            if (!TryProjectPoint(ring.Center, out center)) return null;
            if (ring.Sector) return BuildSector(ring, samples, center);
            ring.Center.GridCircle(ring.RadiusNm * OverlayConstants.UnitsPerNm, _locations, samples);
            if (_locations.Count == 0)
                throw new InvalidOperationException("ring geometry projection failed");
            return BuildCircle(ring, center);
        }

        // 投影地图位置，非有限坐标抛错，视界背面返回 false。
        private bool TryProjectPoint(GeoPosition location, out Point point)
        {
            bool visible = _map.TryLocationToView(location, out point);
            if (!IsFinite(point))
                throw new InvalidOperationException("map point projection failed");
            return visible;
        }

        // 按精确距离和方位投影环上一点。
        private bool TryProjectRingPoint(Ring ring, float bearing, out Point point)
        {
            return TryProjectRadialPoint(ring, bearing, ring.RadiusNm, out point);
        }

        // 按方位和海里距离投影扇区径向边上的点。
        private bool TryProjectRadialPoint(Ring ring, float bearing, float distanceNm, out Point point)
        {
            bearing %= 360f;
            if (bearing < 0f) bearing += 360f;
            GeoPosition target = ring.Center.OffsetByDistanceOnHeadingUnity(distanceNm * 1.852f, bearing);
            return TryProjectPoint(target, out point);
        }

        // 从可见环心向不可见端点二分，返回径向边最后一个可见点。
        private Point FindRadialHorizon(Ring ring, float bearing, Point center, float maxRadiusNm)
        {
            float visible = 0f;
            float hidden = 1f;
            Point point = center;
            for (int i = 0; i < 16; i++)
            {
                float middle = (visible + hidden) * 0.5f;
                Point candidate;
                if (TryProjectRadialPoint(ring, bearing, maxRadiusNm * middle, out candidate))
                {
                    visible = middle;
                    point = candidate;
                }
                else hidden = middle;
            }
            return point;
        }

        // 从可见弧点向不可见弧点二分，返回弧段最后一个可见点。
        private Point FindArcHorizon(Ring ring, float visibleBearing, float hiddenBearing, Point visiblePoint)
        {
            float visible = visibleBearing;
            float hidden = hiddenBearing;
            Point point = visiblePoint;
            for (int i = 0; i < 16; i++)
            {
                float middle = (visible + hidden) * 0.5f;
                Point candidate;
                if (TryProjectRingPoint(ring, middle, out candidate))
                {
                    visible = middle;
                    point = candidate;
                }
                else hidden = middle;
            }
            return point;
        }

        // 收集扇区直边从环心到最远端点或视界的可见点。
        private void BuildSectorEdge(Ring ring, Point center, float bearing, List<Point> edge, out bool complete, out bool inside)
        {
            edge.Clear();
            edge.Add(center);
            complete = false;
            inside = Inside(center);
            float maxRadius = ring.SectorEdgesNm[ring.SectorEdgesNm.Length - 1];
            Point point;
            if (TryProjectRadialPoint(ring, bearing, maxRadius, out point))
            {
                edge.Add(point);
                complete = true;
                if (!Inside(point)) inside = false;
            }
            else
            {
                edge.Add(FindRadialHorizon(ring, bearing, center, maxRadius));
            }
        }

        // 将内档弧的可见端点吸附到最外档共享直边上。
        private void SnapSectorArc(Ring ring, Point center)
        {
            if (_points.Count < 2) return;
            float maxRadius = ring.SectorEdgesNm[ring.SectorEdgesNm.Length - 1];
            if (_pointVisible[0])
            {
                Point startRay;
                if (!TryProjectRadialPoint(ring, ring.StartBearing, maxRadius, out startRay))
                    startRay = FindRadialHorizon(ring, ring.StartBearing, center, maxRadius);
                _points[0] = SnapToRay(center, _points[0], startRay);
            }
            int last = _points.Count - 1;
            if (_pointVisible[last])
            {
                Point endRay;
                if (!TryProjectRadialPoint(ring, ring.StartBearing + ring.Span, maxRadius, out endRay))
                    endRay = FindRadialHorizon(ring, ring.StartBearing + ring.Span, center, maxRadius);
                _points[last] = SnapToRay(center, _points[last], endRay);
            }
        }

        // 将点沿环心射线移动到指定方向，保持屏幕距离。
        private static Point SnapToRay(Point center, Point point, Point rayPoint)
        {
            double dx = (double)point.X - center.X;
            double dy = (double)point.Y - center.Y;
            double rx = (double)rayPoint.X - center.X;
            double ry = (double)rayPoint.Y - center.Y;
            double length = Math.Sqrt(dx * dx + dy * dy);
            double rayLength = Math.Sqrt(rx * rx + ry * ry);
            if (!(length > 0.0) || !(rayLength > 0.0)) return point;
            if (length > rayLength) length = rayLength;
            return new Point((float)(center.X + rx / rayLength * length),
                (float)(center.Y + ry / rayLength * length));
        }

        // 投影扇区并建立径向边界与圆弧。
        private StreamGeometry BuildSector(Ring ring, int ringSamples, Point center)
        {
            float middle = ring.StartBearing + ring.Span * 0.5f;
            int samples = Mathf.Max(2, Mathf.RoundToInt(ringSamples * ring.Span / 360f));
            int visibleCount = 0;
            for (int i = 0; i <= samples; i++)
            {
                float bearing = ring.StartBearing + ring.Span * i / samples;
                Point point;
                bool visible = TryProjectRingPoint(ring, bearing, out point);
                _points.Add(point);
                _pointVisible.Add(visible);
                if (visible) visibleCount++;
            }
            if (ring.Label != null)
            {
                Point anchor;
                _anchorVisible = TryProjectRingPoint(ring, middle, out anchor);
                if (_anchorVisible)
                {
                    _anchorX = anchor.X;
                    _anchorY = anchor.Y;
                }
            }
            _centerX = center.X;
            _centerY = center.Y;
            bool hasEdges = ring.DrawSectorEdges;
            if (!hasEdges && visibleCount == 0) return null;
            if (!hasEdges && ring.SectorEdgesNm != null) SnapSectorArc(ring, center);
            bool startComplete = false;
            bool startInside = true;
            bool endComplete = false;
            bool endInside = true;
            if (hasEdges)
            {
                BuildSectorEdge(ring, center, ring.StartBearing, _edgeStart, out startComplete, out startInside);
                BuildSectorEdge(ring, center, ring.StartBearing + ring.Span, _edgeEnd, out endComplete, out endInside);
            }
            bool allVisible = visibleCount == _points.Count;
            bool allInside = !_clipEnabled || AllInside(_points);
            StreamGeometry geometry = new StreamGeometry();
            using (StreamGeometryContext context = geometry.Open())
            {
                if (allVisible && (hasEdges
                    ? (startComplete && endComplete && startInside && endInside && Inside(center) && allInside)
                    : allInside))
                {
                    if (hasEdges)
                    {
                        context.BeginFigure(center, false, false);
                        for (int i = 1; i < _edgeStart.Count; i++) context.LineTo(_edgeStart[i], true, false);
                        context.BeginFigure(center, false, false);
                        for (int i = 1; i < _edgeEnd.Count; i++) context.LineTo(_edgeEnd[i], true, false);
                        context.BeginFigure(_points[0], false, false);
                        for (int i = 1; i < _points.Count; i++) context.LineTo(_points[i], true, false);
                    }
                    else
                    {
                        context.BeginFigure(_points[0], false, false);
                        for (int i = 1; i < _points.Count; i++) context.LineTo(_points[i], true, false);
                    }
                }
                else
                {
                    bool drawing = false;
                    if (hasEdges)
                    {
                        for (int i = 0; i < _edgeStart.Count - 1; i++)
                            EmitSegment(context, _edgeStart[i], _edgeStart[i + 1], ref drawing);
                        drawing = false;
                        for (int i = 0; i < _edgeEnd.Count - 1; i++)
                            EmitSegment(context, _edgeEnd[i], _edgeEnd[i + 1], ref drawing);
                        drawing = false;
                    }
                    for (int i = 1; i < _points.Count; i++)
                    {
                        bool previous = _pointVisible[i - 1];
                        bool current = _pointVisible[i];
                        if (previous && current)
                        {
                            EmitSegment(context, _points[i - 1], _points[i], ref drawing);
                        }
                        else if (previous)
                        {
                            float startBearing = ring.StartBearing + ring.Span * (i - 1) / samples;
                            float endBearing = ring.StartBearing + ring.Span * i / samples;
                            EmitSegment(context, _points[i - 1],
                                FindArcHorizon(ring, startBearing, endBearing, _points[i - 1]), ref drawing);
                            drawing = false;
                        }
                        else if (current)
                        {
                            float startBearing = ring.StartBearing + ring.Span * (i - 1) / samples;
                            float endBearing = ring.StartBearing + ring.Span * i / samples;
                            drawing = false;
                            EmitSegment(context,
                                FindArcHorizon(ring, endBearing, startBearing, _points[i]), _points[i], ref drawing);
                        }
                        else
                        {
                            drawing = false;
                        }
                    }
                }
            }
            return geometry;
        }

        // 投影整圆并保留环顶标签锚点。
        private StreamGeometry BuildCircle(Ring ring, Point center)
        {
            int visibleCount = 0;
            for (int i = 0; i < _locations.Count; i++)
            {
                Point point;
                bool visible = TryProjectPoint(_locations[i], out point);
                _points.Add(point);
                _pointVisible.Add(visible);
                if (visible) visibleCount++;
            }
            if (visibleCount < 2) return null;
            if (ring.Kind == RingKind.Visual)
                return BuildVisualCircle(visibleCount == _points.Count);
            if (ring.Label != null)
            {
                int top = 0;
                for (int i = 1; i < _points.Count; i++)
                    if (_points[i].Y < _points[top].Y) top = i;
                _anchorVisible = _pointVisible[top];
                if (_anchorVisible)
                {
                    _anchorX = center.X;
                    _anchorY = _points[top].Y;
                }
            }
            bool allVisible = visibleCount == _points.Count;
            StreamGeometry geometry = new StreamGeometry();
            using (StreamGeometryContext context = geometry.Open())
            {
                if (allVisible && (!_clipEnabled || AllInside(_points)))
                {
                    context.BeginFigure(_points[0], false, true);
                    for (int i = 1; i < _points.Count; i++) context.LineTo(_points[i], true, false);
                }
                else
                {
                    bool drawing = false;
                    for (int i = 0; i < _points.Count; i++)
                    {
                        int next = (i + 1) % _points.Count;
                        if (_pointVisible[i] && _pointVisible[next])
                            EmitSegment(context, _points[i], _points[next], ref drawing);
                        else
                            drawing = false;
                    }
                }
            }
            return geometry;
        }

        // 构建只填充的视觉环闭合多边形。
        private StreamGeometry BuildVisualCircle(bool allVisible)
        {
            if (!allVisible) return null;
            List<Point> polygon = _points;
            if (_clipEnabled && !AllInside(_points))
            {
                if (!ClipPolygonToBounds()) return null;
                polygon = _polygon;
            }
            StreamGeometry geometry = new StreamGeometry();
            using (StreamGeometryContext context = geometry.Open())
            {
                context.BeginFigure(polygon[0], false, true);
                for (int i = 1; i < polygon.Count; i++) context.LineTo(polygon[i], true, false);
            }
            return geometry;
        }

        // 将视觉环采样多边形裁到扩展视口。
        private bool ClipPolygonToBounds()
        {
            _polygon.Clear();
            _polygon.AddRange(_points);
            if (!ClipPolygonEdge(_polygon, _polygonScratch, true, _clipLeft, true)
                || !ClipPolygonEdge(_polygonScratch, _polygon, true, _clipRight, false)
                || !ClipPolygonEdge(_polygon, _polygonScratch, false, _clipTop, true)
                || !ClipPolygonEdge(_polygonScratch, _polygon, false, _clipBottom, false)) return false;
            return _polygon.Count >= 3;
        }

        // 用一条视口边界裁剪多边形。
        private static bool ClipPolygonEdge(List<Point> input, List<Point> output, bool vertical, float bound, bool keepGreater)
        {
            output.Clear();
            if (input.Count == 0) return false;
            Point previous = input[input.Count - 1];
            bool previousInside = PolygonInside(previous, vertical, bound, keepGreater);
            for (int i = 0; i < input.Count; i++)
            {
                Point current = input[i];
                bool currentInside = PolygonInside(current, vertical, bound, keepGreater);
                if (currentInside != previousInside)
                    output.Add(PolygonIntersection(previous, current, vertical, bound));
                if (currentInside) output.Add(current);
                previous = current;
                previousInside = currentInside;
            }
            return output.Count > 0;
        }

        // 判断点是否在指定视口边界内侧。
        private static bool PolygonInside(Point point, bool vertical, float bound, bool keepGreater)
        {
            float value = vertical ? point.X : point.Y;
            return keepGreater ? value >= bound : value <= bound;
        }

        // 求多边形边与视口边界的交点。
        private static Point PolygonIntersection(Point previous, Point current, bool vertical, float bound)
        {
            double ax = previous.X;
            double ay = previous.Y;
            double bx = current.X;
            double by = current.Y;
            if (vertical)
            {
                double t = (bound - ax) / (bx - ax);
                return new Point(bound, (float)(ay + t * (by - ay)));
            }
            double u = (bound - ay) / (by - ay);
            return new Point((float)(ax + u * (bx - ax)), bound);
        }

        // 投影发现连线并在显示位置无效时回退真实位置。
        private StreamGeometry BuildLinkGeometry(LineLink link)
        {
            Point start;
            if (!TryProjectPoint(link.Source.Position.Value, out start)) return null;
            GeoPosition endLocation = link.Target.Position.Value;
            GeoPosition displayed = link.TargetVehicle.Position.Value;
            if (HasDisplayPosition(displayed)) endLocation = displayed;
            Point end;
            if (!TryProjectPoint(endLocation, out end)) return null;
            if (_clipEnabled)
            {
                bool startCut;
                bool endCut;
                if (!ClipSegment(ref start, ref end, out startCut, out endCut)) return null;
            }
            StreamGeometry geometry = new StreamGeometry();
            using (StreamGeometryContext context = geometry.Open())
            {
                context.BeginFigure(start, false, false);
                context.LineTo(end, true, false);
            }
            return geometry;
        }

        // 判断显示位置非零且经纬度和高度均为有限值。
        private static bool HasDisplayPosition(GeoPosition position)
        {
            return (position._latitude != 0.0 || position._longitude != 0.0)
                && !double.IsNaN(position._latitude) && !double.IsNaN(position._longitude)
                && !double.IsInfinity(position._latitude) && !double.IsInfinity(position._longitude)
                && !double.IsNaN(position._height) && !double.IsInfinity(position._height);
        }

        // 设置四周各外扩一个视口最大边的裁剪框。
        private void UpdateClipBounds()
        {
            float width = _map.ActualWidth;
            float height = _map.ActualHeight;
            if (width < 2f || height < 2f)
            {
                _clipEnabled = false;
                return;
            }
            float margin = Mathf.Max(width, height);
            _clipLeft = -margin;
            _clipTop = -margin;
            _clipRight = width + margin;
            _clipBottom = height + margin;
            _clipEnabled = true;
        }

        // 判断点是否位于扩展视口内。
        private bool Inside(Point point)
        {
            return !_clipEnabled || (point.X >= _clipLeft && point.X <= _clipRight
                && point.Y >= _clipTop && point.Y <= _clipBottom);
        }

        // 判断所有点是否都位于扩展视口内。
        private bool AllInside(List<Point> points)
        {
            if (!_clipEnabled) return true;
            for (int i = 0; i < points.Count; i++) if (!Inside(points[i])) return false;
            return true;
        }

        // 按可见性和裁剪范围追加一段路径。
        private void EmitSegment(StreamGeometryContext context, Point start, Point end, ref bool drawing)
        {
            if (_clipEnabled)
            {
                EmitClipped(context, start, end, ref drawing);
                return;
            }
            if (!drawing) context.BeginFigure(start, false, false);
            context.LineTo(end, true, false);
            drawing = true;
        }

        // 裁剪线段并将其拼接到当前路径或新路径。
        private void EmitClipped(StreamGeometryContext context, Point start, Point end, ref bool drawing)
        {
            bool startCut;
            bool endCut;
            if (!ClipSegment(ref start, ref end, out startCut, out endCut))
            {
                drawing = false;
                return;
            }
            if (!drawing || startCut) context.BeginFigure(start, false, false);
            context.LineTo(end, true, false);
            drawing = !endCut;
        }

        // 使用参数区间将线段裁剪到扩展视口。
        private bool ClipSegment(ref Point start, ref Point end, out bool startCut, out bool endCut)
        {
            startCut = false;
            endCut = false;
            double x = start.X;
            double y = start.Y;
            double dx = end.X - x;
            double dy = end.Y - y;
            double entering = 0.0;
            double leaving = 1.0;
            if (!ClipAxis(x, dx, _clipLeft, _clipRight, ref entering, ref leaving)
                || !ClipAxis(y, dy, _clipTop, _clipBottom, ref entering, ref leaving)) return false;
            if (entering > 0.0)
            {
                start = new Point((float)(x + entering * dx), (float)(y + entering * dy));
                startCut = true;
            }
            if (leaving < 1.0)
            {
                end = new Point((float)(x + leaving * dx), (float)(y + leaving * dy));
                endCut = true;
            }
            return true;
        }

        // 用一个坐标轴的两侧边界收紧线段参数区间。
        private static bool ClipAxis(double origin, double delta, double minimum, double maximum,
            ref double entering, ref double leaving)
        {
            if (delta == 0.0) return origin >= minimum && origin <= maximum;
            double first = (minimum - origin) / delta;
            double second = (maximum - origin) / delta;
            if (first > second)
            {
                double swap = first;
                first = second;
                second = swap;
            }
            if (first > entering) entering = first;
            if (second < leaving) leaving = second;
            return entering <= leaving;
        }

        // 判断投影点坐标是否有限。
        private static bool IsFinite(Point point)
        {
            return !float.IsNaN(point.X) && !float.IsInfinity(point.X)
                && !float.IsNaN(point.Y) && !float.IsInfinity(point.Y);
        }

        // 按需创建不带背景和投影的范围标签。
        private TextBlock EnsureLabel(RingSlot slot)
        {
            if (slot.Label != null) return slot.Label;
            TextBlock label = new TextBlock();
            label.IsHitTestVisible = false;
            label.FontSize = 10f;
            label.Foreground = _palette.DefaultLabelBrush;
            label.TextAlignment = TextAlignment.Center;
            slot.Label = label;
            _labels.Children.Add(label);
            return label;
        }

        // 将整圆标签放在环顶，将扇区标签放在弧中点外侧。
        private void UpdateLabel(RingSlot slot, Ring ring)
        {
            if (ring.Label == null)
            {
                if (slot.Label != null) slot.Label.Visibility = Visibility.Collapsed;
                return;
            }
            if (!_anchorVisible)
            {
                if (slot.Label != null) slot.Label.Visibility = Visibility.Collapsed;
                return;
            }
            TextBlock label = EnsureLabel(slot);
            label.Foreground = _palette.LabelBrush(ring);
            if (slot.LabelText != ring.Label)
            {
                label.Text = ring.Label;
                label.Visibility = Visibility.Visible;
                label.Measure(new Size(float.PositiveInfinity, float.PositiveInfinity));
                float measuredWidth = label.DesiredSize.Width;
                float measuredHeight = label.DesiredSize.Height;
                if (!(measuredWidth > 0f) || !(measuredHeight > 0f)
                    || float.IsInfinity(measuredWidth) || float.IsInfinity(measuredHeight))
                    throw new InvalidOperationException("label measurement failed");
                slot.LabelText = ring.Label;
                slot.LabelWidth = measuredWidth;
                slot.LabelHeight = measuredHeight;
            }
            float width = slot.LabelWidth;
            float height = slot.LabelHeight;
            float left;
            float top;
            if (ring.Sector)
            {
                double dx = (double)_anchorX - _centerX;
                double dy = (double)_anchorY - _centerY;
                double length = Math.Sqrt(dx * dx + dy * dy);
                if (!(length > 0.001))
                    throw new InvalidOperationException("sector label direction unavailable");
                float unitX = (float)(dx / length);
                float unitY = (float)(dy / length);
                float support = Mathf.Abs(unitX) * width * 0.5f + Mathf.Abs(unitY) * height * 0.5f;
                float offset = support + 2f;
                left = _anchorX + unitX * offset - width * 0.5f;
                top = _anchorY + unitY * offset - height * 0.5f;
            }
            else
            {
                left = _anchorX - width * 0.5f;
                top = _anchorY - height - 2f;
            }
            float mapWidth = _map.ActualWidth;
            float mapHeight = _map.ActualHeight;
            if (mapWidth >= 2f && mapHeight >= 2f
                && (left + width < -50f || left > mapWidth + 50f || top + height < -50f || top > mapHeight + 50f))
            {
                label.Visibility = Visibility.Collapsed;
                return;
            }
            Canvas.SetLeft(label, left);
            Canvas.SetTop(label, top);
            label.Visibility = Visibility.Visible;
        }
    }

    // 协调一张地图的数据收集、绘制和性能采样。
    internal sealed class RingMapView
    {
        private readonly MapBase _map;
        private readonly RingCollector _rings;
        private readonly LinkCollector _links;
        private readonly OverlayRenderer _renderer;
        private readonly List<Ring> _frameRings = new List<Ring>();
        private readonly EventHandler<ViewportChangedEventArgs> _viewportHandler;

        internal RingMapView(MapBase map)
        {
            _map = map;
            _rings = new RingCollector(map);
            _links = new LinkCollector(map);
            _renderer = new OverlayRenderer(map);
            _viewportHandler = delegate(object sender, ViewportChangedEventArgs args) { RingOverlay.TickView(this); };
            map.ViewportChanged += _viewportHandler;
        }

        internal MapBase Map { get { return _map; } }
        internal bool Alive { get { return VisualTreeHelper.GetParent(_map) != null; } }

        // 按五个计时点完成一个地图 Tick。
        internal void Tick()
        {
            if (!SAOverlayPlugin.Settings.AnyMapLayerEnabled)
            {
                Hide();
                return;
            }
            double started = Time.realtimeSinceStartupAsDouble;
            PerfMonitor.BeginTick(started);
            _frameRings.Clear();
            _rings.Collect(_frameRings);
            double ringsCollected = Time.realtimeSinceStartupAsDouble;
            _links.Collect();
            double linksCollected = Time.realtimeSinceStartupAsDouble;
            _renderer.BeginFrame();
            _renderer.RenderLinks(_links.Links);
            double linksRendered = Time.realtimeSinceStartupAsDouble;
            _renderer.RenderRings(_frameRings);
            double finished = Time.realtimeSinceStartupAsDouble;
            PerfMonitor.Accumulate(linksCollected - started, finished - started, _frameRings.Count, _links.Links.Count,
                ringsCollected - started, linksRendered - linksCollected, finished - linksRendered, finished);
        }

        // 折叠当前地图图层。
        internal void Hide()
        {
            _renderer.Hide();
        }

        // 解除视口事件并释放当前地图持有的数据。
        internal void Detach()
        {
            _map.ViewportChanged -= _viewportHandler;
            try
            {
                _renderer.Detach();
            }
            finally
            {
                _rings.Reset();
                _links.Reset();
                _frameRings.Clear();
            }
        }
    }

    // 管理全部地图视图并隔离地图运行期异常。
    internal static class RingOverlay
    {
        private static readonly List<RingMapView> Views = new List<RingMapView>();

        // 为新地图创建唯一叠加视图。
        internal static void OnMapRendered(MapBase map)
        {
            if (map == null) return;
            for (int i = 0; i < Views.Count; i++) if (Views[i].Map == map) return;
            try
            {
                Views.Add(new RingMapView(map));
                SAOverlayPlugin.Log.LogInfo("SA Overlay layer attached to map.");
            }
            catch (Exception e)
            {
                ReportAttachFailure(e);
            }
        }

        // 刷新存活地图，并在清理前从列表移除失效视图。
        internal static void Update()
        {
            for (int i = Views.Count - 1; i >= 0; i--)
            {
                RingMapView view = Views[i];
                bool alive = false;
                try
                {
                    alive = view.Alive;
                }
                catch (Exception e)
                {
                    ReportUpdateFailure(e);
                }
                if (alive)
                {
                    TickView(view);
                    continue;
                }
                Views.RemoveAt(i);
                try
                {
                    view.Detach();
                }
                catch (Exception e)
                {
                    ReportUpdateFailure(e);
                }
            }
        }

        // 为 Update 和 ViewportChanged 提供一致的异常隔离。
        internal static void TickView(RingMapView view)
        {
            try
            {
                view.Tick();
            }
            catch (Exception e)
            {
                try
                {
                    view.Hide();
                }
                catch (Exception hideError)
                {
                    SAOverlayPlugin.LogErrorOnce("SA Overlay hide failed", hideError);
                }
                ReportUpdateFailure(e);
            }
        }

        // 记录图层挂载失败，同一异常不重复。
        private static void ReportAttachFailure(Exception error)
        {
            SAOverlayPlugin.LogErrorOnce("map layer attach failed", error);
        }

        // 记录运行期更新失败，同一异常不重复。
        internal static void ReportUpdateFailure(Exception error)
        {
            SAOverlayPlugin.LogErrorOnce("SA Overlay update failed", error);
        }

        // 隐藏全部地图图层。
        internal static void Hide()
        {
            for (int i = 0; i < Views.Count; i++) Views[i].Hide();
        }

        // 逐个清理视图并保证管理列表最终清空。
        internal static void Clear()
        {
            try
            {
                for (int i = 0; i < Views.Count; i++)
                {
                    try
                    {
                        Views[i].Detach();
                    }
                    catch (Exception e)
                    {
                        ReportUpdateFailure(e);
                    }
                }
            }
            finally
            {
                Views.Clear();
            }
        }
    }

    // 汇总所有地图共享的十秒性能窗口。
    internal static class PerfMonitor
    {
        private static double _windowStart;
        private static double _lastTick;
        private static int _ticks;
        private static int _ringSum;
        private static int _ringMax;
        private static int _linkSum;
        private static int _linkMax;
        private static double _collectSum;
        private static double _collectMax;
        private static double _tickSum;
        private static double _tickMax;
        private static double _refreshSum;
        private static double _refreshMax;
        private static int _refreshCount;
        private static double _collectRingsSum;
        private static double _collectRingsMax;
        private static double _linkRenderSum;
        private static double _linkRenderMax;
        private static double _ringDrawSum;
        private static double _ringDrawMax;
        private static int _gcAtLastLog;
        private static bool _hasGcBaseline;

        // 在收集前建立窗口，确保同 Tick 的航迹样本不会被重置。
        internal static void BeginTick(double now)
        {
            EnsureWindow(now);
            _lastTick = now;
        }

        // 写入一次实际航迹刷新样本。
        internal static void AddRefresh(double milliseconds)
        {
            _refreshCount++;
            AddStage(milliseconds, ref _refreshSum, ref _refreshMax);
        }

        // 累加一个地图 Tick 并按固定字段顺序输出窗口统计。
        internal static void Accumulate(double collectSeconds, double totalSeconds, int rings, int links,
            double collectRingsSeconds, double linkRenderSeconds, double ringDrawSeconds, double now)
        {
            _lastTick = now;
            double collectMilliseconds = collectSeconds * 1000.0;
            double totalMilliseconds = totalSeconds * 1000.0;
            _ticks++;
            _ringSum += rings;
            if (rings > _ringMax) _ringMax = rings;
            _linkSum += links;
            if (links > _linkMax) _linkMax = links;
            AddStage(collectMilliseconds, ref _collectSum, ref _collectMax);
            AddStage(totalMilliseconds, ref _tickSum, ref _tickMax);
            AddStage(collectRingsSeconds * 1000.0, ref _collectRingsSum, ref _collectRingsMax);
            AddStage(linkRenderSeconds * 1000.0, ref _linkRenderSum, ref _linkRenderMax);
            AddStage(ringDrawSeconds * 1000.0, ref _ringDrawSum, ref _ringDrawMax);
            double elapsed = now - _windowStart;
            if (elapsed < 10.0) return;
            int gcNow = GC.CollectionCount(0);
            int gcDelta = _hasGcBaseline ? gcNow - _gcAtLastLog : 0;
            _gcAtLastLog = gcNow;
            _hasGcBaseline = true;
            OverlaySettings settings = SAOverlayPlugin.Settings;
            SAOverlayPlugin.Log.LogInfo("perf(" + Number(elapsed, "0") + "s): ticks=" + Integer(_ticks)
                + ", avg=" + Number(_tickSum / _ticks, "0.00") + " ms, max=" + Number(_tickMax, "0.00") + " ms"
                + ", collect avg=" + Number(_collectSum / _ticks, "0.00") + " ms, max=" + Number(_collectMax, "0.00") + " ms"
                + ", rings avg=" + Number((float)_ringSum / _ticks, "0.0") + ", max=" + Integer(_ringMax)
                + ", links avg=" + Number((float)_linkSum / _ticks, "0.0") + ", max=" + Integer(_linkMax)
                + ", linkRefresh avg=" + Number(_refreshCount > 0 ? _refreshSum / _refreshCount : 0.0, "0.00")
                + " ms, max=" + Number(_refreshMax, "0.00") + " ms"
                + ", collectRings avg=" + Number(_collectRingsSum / _ticks, "0.00") + " ms, max=" + Number(_collectRingsMax, "0.00") + " ms"
                + ", linkRender avg=" + Number(_linkRenderSum / _ticks, "0.00") + " ms, max=" + Number(_linkRenderMax, "0.00") + " ms"
                + ", ringDraw avg=" + Number(_ringDrawSum / _ticks, "0.00") + " ms, max=" + Number(_ringDrawMax, "0.00") + " ms"
                + ", gc0=" + Integer(gcDelta)
                + ", modes=" + settings.VisualMode + "/" + settings.AirRadarMode + "/"
                + settings.SurfaceRadarMode + "/" + settings.PassiveSonarMode + "/"
                + settings.SamMode + "/" + settings.SensorLineMode);
            ResetWindow(now);
        }

        // 在首个样本或空闲恢复时初始化统计窗口。
        private static void EnsureWindow(double now)
        {
            if (_windowStart > 0.0 && now - _lastTick <= 5.0) return;
            ResetWindow(now);
            _hasGcBaseline = false;
        }

        // 累加一个 Tick 阶段耗时。
        private static void AddStage(double milliseconds, ref double sum, ref double max)
        {
            sum += milliseconds;
            if (milliseconds > max) max = milliseconds;
        }

        // 清除窗口样本而不读取 GC 计数。
        private static void ResetWindow(double now)
        {
            _windowStart = now;
            _ticks = 0;
            _ringSum = 0;
            _ringMax = 0;
            _linkSum = 0;
            _linkMax = 0;
            _collectSum = 0.0;
            _collectMax = 0.0;
            _tickSum = 0.0;
            _tickMax = 0.0;
            _refreshSum = 0.0;
            _refreshMax = 0.0;
            _refreshCount = 0;
            _collectRingsSum = 0.0;
            _collectRingsMax = 0.0;
            _linkRenderSum = 0.0;
            _linkRenderMax = 0.0;
            _ringDrawSum = 0.0;
            _ringDrawMax = 0.0;
        }

        // 使用不变文化格式化性能浮点数。
        private static string Number(double value, string format)
        {
            return value.ToString(format, CultureInfo.InvariantCulture);
        }

        // 使用不变文化格式化性能整数。
        private static string Integer(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }
    }

    // 在游戏性设置面板末尾注入八个叠加选项。
    internal static class OptionsMenuPatch
    {
        private static readonly HashSet<string> ReportedWarnings = new HashSet<string>();

        // 以统一优先级挂接设置页构造函数。
        internal static void Apply(Harmony harmony)
        {
            MethodBase constructor = AccessTools.Constructor(typeof(OptionsMenuView), Type.EmptyTypes);
            if (constructor == null) throw new MissingMethodException("OptionsMenuView()");
            MethodInfo postfix = AccessTools.Method(typeof(OptionsMenuPatch), "Postfix", new Type[] { typeof(OptionsMenuView) });
            if (postfix == null) throw new MissingMethodException("OptionsMenuPatch.Postfix");
            harmony.Patch(constructor, null, new HarmonyMethod(postfix, SAOverlayPlugin.PatchPriority));
        }

        // 依次创建七项三态设置和 Side Mark。
        private static void Postfix(OptionsMenuView __instance)
        {
            try
            {
                CheckBox anchor = GameUIAccess.FindGameplayAnchor(__instance);
                if (anchor == null)
                {
                    WarnOnce("gameplay option controls not found");
                    return;
                }
                Panel parent = GameUIAccess.FindGameplayParent(anchor);
                if (parent == null)
                {
                    WarnOnce("gameplay option parent not found");
                    return;
                }
                for (int i = 0; i < OverlaySettings.ModeDefinitions.Length; i++)
                    AddModeRow(__instance, parent, OverlaySettings.ModeDefinitions[i], anchor);
                AddSideMarkRow(__instance, parent, anchor);
            }
            catch (Exception e)
            {
                WarnOnce("option injection failed: " + e);
            }
        }

        // 添加一项 Off、Selected、All 设置。
        private static void AddModeRow(OptionsMenuView view, Panel parent, ModeSettingDefinition definition, CheckBox anchor)
        {
            AddComboRow(view, parent, definition.Label, new string[] { "Off", "Selected", "All" },
                (int)SAOverlayPlugin.Settings.GetMode(definition.Category), delegate(int index)
                {
                    if (index >= 0 && index <= 2) SAOverlayPlugin.SetMode(definition.Category, (RingMode)index);
                }, anchor);
        }

        // 添加 Side Mark 的 Off、On 设置。
        private static void AddSideMarkRow(OptionsMenuView view, Panel parent, CheckBox anchor)
        {
            AddComboRow(view, parent, OverlaySettings.SideMarkLabel, new string[] { "Off", "On" },
                SAOverlayPlugin.Settings.SideMarkIndex, delegate(int index)
                {
                    if (index >= 0 && index <= 1) SAOverlayPlugin.SetSideMarkMode(index);
                }, anchor);
        }

        // 创建一行标签与下拉框。
        private static void AddComboRow(OptionsMenuView view, Panel parent, string text, string[] options,
            int selectedIndex, Action<int> changed, CheckBox anchor)
        {
            DockPanel row = new DockPanel();
            row.HorizontalAlignment = HorizontalAlignment.Stretch;
            row.Margin = new Thickness(0f, 0f, 0f, 15f);
            TextBlock label = new TextBlock();
            label.Text = text;
            label.MinWidth = 150f;
            label.VerticalAlignment = VerticalAlignment.Center;
            GameUIAccess.ApplyLabelStyle(view, label, anchor);
            ComboBox combo = new ComboBox();
            GameUIAccess.ApplyComboStyle(view, combo);
            combo.ItemsSource = options;
            combo.SelectedIndex = selectedIndex;
            combo.SelectionChanged += delegate(object sender, SelectionChangedEventArgs args)
            {
                changed(combo.SelectedIndex);
            };
            row.Children.Add(label);
            row.Children.Add(combo);
            parent.Children.Add(row);
        }

        // 按内容去重记录设置注入警告。
        private static void WarnOnce(string message)
        {
            if (!ReportedWarnings.Add(message)) return;
            SAOverlayPlugin.Log.LogWarning(message);
        }
    }

    // 在地图渲染完成后注册叠加视图。
    internal static class RenderedLayerPatch
    {
        // 以统一优先级挂接 RenderedLayer.OnRender。
        internal static void Apply(Harmony harmony)
        {
            MethodInfo target = AccessTools.Method(typeof(RenderedLayer), "OnRender");
            if (target == null) throw new MissingMethodException("RenderedLayer.OnRender");
            MethodInfo postfix = AccessTools.Method(typeof(RenderedLayerPatch), "Postfix");
            if (postfix == null) throw new MissingMethodException("RenderedLayerPatch.Postfix");
            harmony.Patch(target, null, new HarmonyMethod(postfix, SAOverlayPlugin.PatchPriority));
        }

        // 将当前地图交给叠加层管理器。
        private static void Postfix(RenderedLayer __instance)
        {
            RingOverlay.OnMapRendered(__instance.ParentMap);
        }
    }

    // 在地图标签中追加噪声文本并跟踪选择和模式变化。
    internal static class ContactDisplayPatch
    {
        private static readonly ConditionalWeakTable<MapUnitViewModel, DisplayState> DisplayStates =
            new ConditionalWeakTable<MapUnitViewModel, DisplayState>();

        private sealed class DisplayState
        {
            internal bool Wrote;
            internal RingMode Mode;
            internal bool Selected;
        }

        // 以统一优先级挂接标签重建和逐帧更新。
        internal static void Apply(Harmony harmony)
        {
            MethodBase display = AccessTools.Method(typeof(MapUnitViewModel), "UpdateContactDisplay", new Type[] { typeof(IUnit) });
            if (display == null) throw new MissingMethodException("MapUnitViewModel.UpdateContactDisplay");
            MethodInfo postfix = AccessTools.Method(typeof(ContactDisplayPatch), "Postfix", new Type[] { typeof(MapUnitViewModel), typeof(IUnit) });
            if (postfix == null) throw new MissingMethodException("ContactDisplayPatch.Postfix");
            harmony.Patch(display, null, new HarmonyMethod(postfix, SAOverlayPlugin.PatchPriority));
            MethodBase update = AccessTools.Method(typeof(MapUnitViewModel), "Update", new Type[0]);
            if (update == null) throw new MissingMethodException("MapUnitViewModel.Update");
            MethodInfo updatePostfix = AccessTools.Method(typeof(ContactDisplayPatch), "UpdatePostfix", new Type[] { typeof(MapUnitViewModel) });
            if (updatePostfix == null) throw new MissingMethodException("ContactDisplayPatch.UpdatePostfix");
            harmony.Patch(update, null, new HarmonyMethod(updatePostfix, SAOverlayPlugin.PatchPriority));
        }

        // 隔离标签刷新异常，避免异常沿游戏调用链传播。
        private static void Postfix(MapUnitViewModel __instance, IUnit unit)
        {
            try
            {
                AppendNoise(__instance, unit);
            }
            catch (Exception e)
            {
                SAOverlayPlugin.LogErrorOnce("SA Overlay noise detail failed", e);
            }
        }

        // 按范围和模式追加噪声块或恢复标签尺寸。
        private static void AppendNoise(MapUnitViewModel instance, IUnit unit)
        {
            NoiseLevels levels = TryCompute(instance, unit);
            if (levels == null)
            {
                MarkHidden(instance);
                return;
            }
            string block = NoiseLabelText.Build(levels);
            string existing = (instance.ContactInfoLine4 ?? string.Empty).TrimEnd();
            instance.ContactInfoLine4 = existing.Length > 0 ? existing + "\n" + block : block;
            GameAccess.BumpLabel(instance);
            MarkShown(instance);
        }

        // 返回满足范围和模式时计算出的噪声，否则返回空。
        private static NoiseLevels TryCompute(MapUnitViewModel instance, IUnit unit)
        {
            RingMode mode = SAOverlayPlugin.Settings.NoiseDetailMode;
            if (mode == RingMode.Off) return null;
            ObjectBase target = unit.BaseObject;
            if (target == null || target.IsDestroyed
                || (!target.IsAirUnit && !(target is Vessel) && !(target is Submarine))) return null;
            if (!GameAccess.IsPlayerUnit(instance, target) && !GameAccess.IsFriendlyUnit(instance, target)
                && !GameAccess.HasLocalSonar(unit as Vehicle)) return null;
            if (mode == RingMode.Selected && !instance.Selected && !GameAccess.IsSelected(target)) return null;
            NoiseLevels levels = NoiseModel.Compute(target);
            return levels.HasPassive || levels.ActiveOn ? levels : null;
        }

        // 隔离逐帧标签状态检查异常，避免异常沿游戏调用链传播。
        private static void UpdatePostfix(MapUnitViewModel __instance)
        {
            try
            {
                TrackNoiseState(__instance);
            }
            catch (Exception e)
            {
                SAOverlayPlugin.LogErrorOnce("SA Overlay noise detail failed", e);
            }
        }

        // 选择或 Noise 模式变化时将相关标签置脏。
        private static void TrackNoiseState(MapUnitViewModel instance)
        {
            RingMode mode = SAOverlayPlugin.Settings.NoiseDetailMode;
            bool selected = mode == RingMode.Selected && IsNoiseSelected(instance);
            DisplayState state;
            if (!DisplayStates.TryGetValue(instance, out state))
            {
                if (!IsNoiseActive(mode, selected)) return;
                state = new DisplayState();
                state.Mode = mode;
                state.Selected = selected;
                DisplayStates.Add(instance, state);
                instance.InvalidateContactDisplay();
                return;
            }
            if (state.Mode == mode && state.Selected == selected) return;
            bool wasActive = IsNoiseActive(state.Mode, state.Selected);
            state.Mode = mode;
            state.Selected = selected;
            if (wasActive || IsNoiseActive(mode, selected)) instance.InvalidateContactDisplay();
        }

        // 判断当前模式和选择状态是否需要噪声块。
        private static bool IsNoiseActive(RingMode mode, bool selected)
        {
            return mode == RingMode.All || (mode == RingMode.Selected && selected);
        }

        // 判断标签自身或对应目标是否被选中。
        private static bool IsNoiseSelected(MapUnitViewModel instance)
        {
            if (instance.Selected) return true;
            ObjectBase target = instance.Unit.BaseObject;
            return target != null && GameAccess.IsSelected(target);
        }

        // 记录本模组已写入噪声块。
        private static void MarkShown(MapUnitViewModel instance)
        {
            DisplayStates.GetValue(instance, CreateState).Wrote = true;
        }

        // 创建标签弱表状态。
        private static DisplayState CreateState(MapUnitViewModel instance)
        {
            return new DisplayState();
        }

        // 噪声块消失后恢复一次标签内容尺寸。
        private static void MarkHidden(MapUnitViewModel instance)
        {
            DisplayState state;
            if (DisplayStates.TryGetValue(instance, out state) && state.Wrote)
            {
                state.Wrote = false;
                GameAccess.BumpLabel(instance);
            }
        }
    }

    // 按真实关系每秒自动标注可见接触。
    internal static class SideMarkOverlay
    {
        private static float _nextScan;

        // 执行限频扫描并隔离运行期异常。
        internal static void Update()
        {
            if (!SAOverlayPlugin.Settings.SideMark) return;
            float now = Time.unscaledTime;
            if (now < _nextScan) return;
            _nextScan = now + 1f;
            try
            {
                ApplyMarks();
            }
            catch (Exception e)
            {
                SAOverlayPlugin.LogErrorOnce("SA Overlay side mark failed", e);
            }
        }

        // 让下一轮扫描立即执行。
        internal static void ResetScan()
        {
            _nextScan = 0f;
        }

        // 扫描合格接触并覆盖其显示关系。
        private static void ApplyMarks()
        {
            Taskforce player = Globals._playerTaskforce;
            if (player == null || player.PlottingTable == null) return;
            Unity.Entities.World world = Unity.Entities.World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated) return;
            IList<Vehicle> vehicles = player.PlottingTable.Vehicles;
            for (int i = 0; i < vehicles.Count; i++)
            {
                Vehicle vehicle = vehicles[i];
                RelationsState relation;
                if (!IsEligible(vehicle, player, out relation)) continue;
                if (vehicle.CurrentRelationship() != relation) vehicle.OverrideRelationship(relation);
            }
        }

        // 判断接触是否符合自动标注条件。
        private static bool IsEligible(Vehicle vehicle, Taskforce player, out RelationsState relation)
        {
            relation = RelationsState.Unknown;
            if (vehicle == null) return false;
            ObjectBase target = vehicle.BaseObject;
            if (target == null || target.IsDestroyed || vehicle.IsDormant.Value
                || !vehicle.IsVisible() || vehicle.GetMapType() == MapVisualType.Invisible) return false;
            Taskforce taskforce = target._taskforce;
            if (taskforce == null || target.IsPlayerObject || IsDisguised(target) || vehicle.UnitTaskforce.Value != null) return false;
            relation = player.RelationshipTo(taskforce);
            return relation != RelationsState.Unknown;
        }

        // 判断目标是否使用伪装身份。
        private static bool IsDisguised(ObjectBase target)
        {
            ObjectBaseParameters parameters = target._obp;
            return parameters != null && !string.IsNullOrEmpty(parameters._disguisedAs);
        }
    }
}
