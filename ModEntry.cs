
using System.Reflection;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;

namespace DynamicShaderFarmPatch;

internal sealed class ModEntry : Mod
{
    private const BindingFlags StaticFlags =
        BindingFlags.Public |
        BindingFlags.NonPublic |
        BindingFlags.Static;

    private const BindingFlags InstanceFlags =
        BindingFlags.Public |
        BindingFlags.NonPublic |
        BindingFlags.Instance;

    private object? liveConfig;

    private readonly Dictionary<PropertyInfo, bool> originalValues = new();

    private bool farmModeActive;

    public override void Entry(IModHelper helper)
    {
        helper.Events.GameLoop.GameLaunched += OnGameLaunched;
        helper.Events.GameLoop.SaveLoaded += OnSaveLoaded;
        helper.Events.Player.Warped += OnWarped;
        helper.Events.GameLoop.ReturnedToTitle += OnReturnedToTitle;

        Monitor.Log(
            "Dynamic Shader Farm Patch loaded. Farm-only shader disabling enabled.",
            LogLevel.Info);
    }

    private void OnGameLaunched(object? sender, GameLaunchedEventArgs e)
    {
        TryGetLiveConfig();
    }

    private void OnSaveLoaded(object? sender, SaveLoadedEventArgs e)
    {
        bool onFarm = IsFarm(Game1.currentLocation?.NameOrUniqueName);

        UpdateFarmMode(onFarm);
    }

    private void OnWarped(object? sender, WarpedEventArgs e)
    {
        bool onFarm = IsFarm(e.NewLocation?.NameOrUniqueName);

        UpdateFarmMode(onFarm);
    }

    private void OnReturnedToTitle(object? sender, ReturnedToTitleEventArgs e)
    {
        RestoreOriginalConfig();

        farmModeActive = false;
        liveConfig = null;
    }

    private static bool IsFarm(string? locationName)
    {
        return string.Equals(
            locationName,
            "Farm",
            StringComparison.OrdinalIgnoreCase);
    }

    private void UpdateFarmMode(bool onFarm)
    {
        if (onFarm)
        {
            DisableShadersOnFarm();
        }
        else
        {
            RestoreOriginalConfig();
        }
    }

    private bool TryGetLiveConfig()
    {
        try
        {
            Assembly? assembly = AppDomain.CurrentDomain
                .GetAssemblies()
                .FirstOrDefault(a =>
                    string.Equals(
                        a.GetName().Name,
                        "DynamicShader",
                        StringComparison.OrdinalIgnoreCase));

            if (assembly is null)
            {
                Monitor.Log(
                    "DynamicShader assembly not found.",
                    LogLevel.Warn);

                return false;
            }

            Type? entryType =
                assembly.GetType("DynamicShader.ModEntry", false);

            PropertyInfo? configProperty =
                entryType?.GetProperty("Config", StaticFlags);

            liveConfig = configProperty?.GetValue(null);

            if (liveConfig is null)
            {
                Monitor.Log(
                    "DynamicShader configuration is unavailable.",
                    LogLevel.Warn);

                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            Monitor.Log(
                "Failed to access DynamicShader configuration: " + ex,
                LogLevel.Error);

            return false;
        }
    }

    private void DisableShadersOnFarm()
    {
        if (!TryGetLiveConfig())
            return;

        if (farmModeActive)
            return;

        Type configType = liveConfig!.GetType();

        originalValues.Clear();

        int changedCount = 0;

        foreach (PropertyInfo property in
            configType.GetProperties(InstanceFlags))
        {
            if (property.PropertyType != typeof(bool))
                continue;

            if (!property.Name.StartsWith(
                "Enable",
                StringComparison.OrdinalIgnoreCase))
                continue;

            MethodInfo? getter = property.GetGetMethod();
            MethodInfo? setter = property.GetSetMethod();

            if (getter is null || setter is null)
                continue;

            try
            {
                bool originalValue =
                    (bool)(property.GetValue(liveConfig) ?? false);

                originalValues[property] = originalValue;

                if (originalValue)
                {
                    property.SetValue(liveConfig, false);
                    changedCount++;
                }
            }
            catch (Exception ex)
            {
                Monitor.Log(
                    $"Could not disable {property.Name}: {ex.Message}",
                    LogLevel.Warn);
            }
        }

        farmModeActive = true;

        Monitor.Log(
            $"Farm mode activated. Disabled {changedCount} DynamicShader effects. " +
            $"Saved {originalValues.Count} original settings.",
            LogLevel.Info);
    }

    private void RestoreOriginalConfig()
    {
        if (!farmModeActive || liveConfig is null)
            return;

        int restoredCount = 0;

        foreach (KeyValuePair<PropertyInfo, bool> entry in originalValues)
        {
            try
            {
                entry.Key.SetValue(liveConfig, entry.Value);
                restoredCount++;
            }
            catch (Exception ex)
            {
                Monitor.Log(
                    $"Could not restore {entry.Key.Name}: {ex.Message}",
                    LogLevel.Warn);
            }
        }

        originalValues.Clear();
        farmModeActive = false;

        Monitor.Log(
            $"Farm mode disabled. Restored {restoredCount} original DynamicShader settings.",
            LogLevel.Info);
    }
}
