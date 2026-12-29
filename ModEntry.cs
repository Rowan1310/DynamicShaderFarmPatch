
using System.Collections;
using System.Globalization;
using System.Reflection;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;

namespace DynamicShaderFarmPatch;

internal sealed class ModEntry : Mod
{
    private const BindingFlags StaticFlags =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

    private const BindingFlags InstanceFlags =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

    private object? liveConfig;
    private bool wasOnFarm;
    private bool hasLocationState;

    public override void Entry(IModHelper helper)
    {
        helper.Events.GameLoop.GameLaunched += OnGameLaunched;
        helper.Events.GameLoop.SaveLoaded += OnSaveLoaded;
        helper.Events.Player.Warped += OnWarped;

        Monitor.Log(
            "Dynamic Shader Farm Patch audit loaded. Config and location monitoring enabled.",
            LogLevel.Info);
    }

    private void OnGameLaunched(object? sender, GameLaunchedEventArgs e)
    {
        TryInspectLiveConfig();
    }

    private void OnSaveLoaded(object? sender, SaveLoadedEventArgs e)
    {
        string locationName =
            Game1.currentLocation?.NameOrUniqueName ?? "<null>";

        wasOnFarm = IsFarmLocation(locationName);
        hasLocationState = true;

        Monitor.Log(
            $"INITIAL LOCATION STATE: {locationName} | onFarm={wasOnFarm}",
            LogLevel.Info);
    }

    private void TryInspectLiveConfig()
    {
        try
        {
            Assembly? assembly = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(a => string.Equals(
                    a.GetName().Name,
                    "DynamicShader",
                    StringComparison.OrdinalIgnoreCase));

            if (assembly is null)
            {
                Monitor.Log(
                    "DynamicShader assembly not found.",
                    LogLevel.Warn);
                return;
            }

            Type? entryType =
                assembly.GetType("DynamicShader.ModEntry", false);

            PropertyInfo? configProperty =
                entryType?.GetProperty("Config", StaticFlags);

            MethodInfo? getter = configProperty?.GetGetMethod(true);
            liveConfig = getter?.Invoke(null, null);

            if (liveConfig is null)
            {
                Monitor.Log(
                    "DynamicShader.ModEntry.Config is null or inaccessible.",
                    LogLevel.Warn);
                return;
            }

            Type configType = liveConfig.GetType();

            Monitor.Log(
                "LIVE CONFIG TYPE: " + configType.FullName,
                LogLevel.Info);

            AuditConfigProperties(configType);
            DumpMembers(liveConfig, "CONFIG", 0);

            Monitor.Log(
                "Config audit finished. No DynamicShader values were changed.",
                LogLevel.Info);
        }
        catch (Exception ex)
        {
            Monitor.Log(
                "Live config inspection failed: " + ex,
                LogLevel.Error);
        }
    }

    private void AuditConfigProperties(Type configType)
    {
        Monitor.Log(
            "CONFIG PROPERTY ACCESS AUDIT BEGIN",
            LogLevel.Info);

        foreach (PropertyInfo property in
            configType.GetProperties(InstanceFlags).OrderBy(p => p.Name))
        {
            MethodInfo? getter = property.GetGetMethod(true);
            MethodInfo? setter = property.GetSetMethod(true);

            string getterAccess = DescribeAccess(getter);
            string setterAccess = DescribeAccess(setter);

            FieldInfo? backingField = configType.GetField(
                "<" + property.Name + ">k__BackingField",
                InstanceFlags);

            Monitor.Log(
                $"CONFIG ACCESS: {property.Name}" +
                $" | type={property.PropertyType.FullName}" +
                $" | getter={getterAccess}" +
                $" | setter={setterAccess}" +
                $" | autoPropertyBackingField={(backingField is not null)}",
                LogLevel.Info);
        }

        Monitor.Log(
            "CONFIG PROPERTY ACCESS AUDIT END",
            LogLevel.Info);
    }

    private static string DescribeAccess(MethodInfo? method)
    {
        if (method is null)
            return "<none>";

        string visibility =
            method.IsPublic ? "public" :
            method.IsFamily ? "protected" :
            method.IsAssembly ? "internal" :
            method.IsPrivate ? "private" : "non-public";

        return visibility + (method.IsStatic ? " static" : " instance");
    }

    private void OnWarped(object? sender, WarpedEventArgs e)
    {
        string oldName =
            e.OldLocation?.NameOrUniqueName ?? "<null>";

        string newName =
            e.NewLocation?.NameOrUniqueName ?? "<null>";

        bool nowOnFarm = IsFarmLocation(newName);

        Monitor.Log(
            $"WARP DETECTED: {oldName} -> {newName} | onFarm={nowOnFarm}",
            LogLevel.Info);

        if (!hasLocationState)
        {
            wasOnFarm = IsFarmLocation(oldName);
            hasLocationState = true;
        }

        if (!wasOnFarm && nowOnFarm)
        {
            Monitor.Log("FARM ENTER DETECTED.", LogLevel.Info);
        }
        else if (wasOnFarm && !nowOnFarm)
        {
            Monitor.Log("FARM EXIT DETECTED.", LogLevel.Info);
        }

        wasOnFarm = nowOnFarm;
    }

    private static bool IsFarmLocation(string locationName)
    {
        return string.Equals(
            locationName,
            "Farm",
            StringComparison.OrdinalIgnoreCase);
    }

    private void DumpMembers(object instance, string prefix, int depth)
    {
        if (depth > 1)
            return;

        Type type = instance.GetType();
        int count = 0;

        foreach (PropertyInfo property in
            type.GetProperties(InstanceFlags).OrderBy(p => p.Name))
        {
            if (++count > 160)
                break;

            MethodInfo? getter = property.GetGetMethod(true);

            if (getter is null || getter.GetParameters().Length != 0)
                continue;

            try
            {
                object? value = getter.Invoke(instance, null);

                LogValue(
                    prefix + ".PROPERTY",
                    property.Name,
                    property.PropertyType,
                    value,
                    depth);
            }
            catch (Exception ex)
            {
                Monitor.Log(
                    prefix + ".PROPERTY " + property.Name +
                    " getter failed: " + ex.GetType().Name +
                    ": " + ex.Message,
                    LogLevel.Warn);
            }
        }

        foreach (FieldInfo field in
            type.GetFields(InstanceFlags).OrderBy(f => f.Name))
        {
            if (++count > 200)
                break;

            try
            {
                object? value = field.GetValue(instance);

                LogValue(
                    prefix + ".FIELD",
                    field.Name,
                    field.FieldType,
                    value,
                    depth);
            }
            catch (Exception ex)
            {
                Monitor.Log(
                    prefix + ".FIELD " + field.Name +
                    " read failed: " + ex.GetType().Name +
                    ": " + ex.Message,
                    LogLevel.Warn);
            }
        }
    }

    private void LogValue(
        string prefix,
        string name,
        Type declaredType,
        object? value,
        int depth)
    {
        string valueText;

        if (value is null)
        {
            valueText = "<null>";
        }
        else if (value is string s)
        {
            valueText = "\"" + s + "\"";
        }
        else if (value is IFormattable formattable)
        {
            valueText = formattable.ToString(
                null,
                CultureInfo.InvariantCulture) ?? "<value>";
        }
        else
        {
            valueText = value.ToString() ?? "<value>";
        }

        Monitor.Log(
            prefix + ": " + name +
            " | declared=" + declaredType.FullName +
            " | value=" + valueText,
            LogLevel.Info);

        if (depth == 0 &&
            value is not null &&
            ShouldInspectNested(value.GetType()))
        {
            DumpMembers(value, name, depth + 1);
        }
    }

    private static bool ShouldInspectNested(Type type)
    {
        if (type.IsPrimitive ||
            type.IsEnum ||
            type == typeof(string))
            return false;

        if (typeof(IEnumerable).IsAssignableFrom(type))
            return false;

        return type.Namespace?.StartsWith(
            "DynamicShader",
            StringComparison.Ordinal) == true;
    }
}
