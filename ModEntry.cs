using System.Reflection;
using StardewModdingAPI;
using StardewModdingAPI.Events;

namespace DynamicShaderFarmPatch;

internal sealed class ModEntry : Mod
{
    private const string TargetAssemblyName = "DynamicShader";

    private static readonly string[] InterestingNames =
    [
        "Config",
        "Apply",
        "Feature",
        "Warp",
        "Read",
        "Write",
        "RenderConfig",
        "Coordinator"
    ];

    public override void Entry(IModHelper helper)
    {
        helper.Events.GameLoop.GameLaunched += OnGameLaunched;

        Monitor.Log(
            "Reflection probe loaded. It will inspect the loaded Dynamic Shader assembly after mods finish loading.",
            LogLevel.Info
        );
    }

    private void OnGameLaunched(object? sender, GameLaunchedEventArgs e)
    {
        Assembly? target = AppDomain.CurrentDomain
            .GetAssemblies()
            .FirstOrDefault(assembly =>
            {
                string? name = assembly.GetName().Name;

                return string.Equals(
                    name,
                    TargetAssemblyName,
                    StringComparison.OrdinalIgnoreCase
                )
                || (name?.Contains(
                    "DynamicShader",
                    StringComparison.OrdinalIgnoreCase
                ) ?? false);
            });

        if (target is null)
        {
            Monitor.Log(
                "Dynamic Shader assembly was not found. Confirm that Dynamic Shader is installed and enabled.",
                LogLevel.Warn
            );
            return;
        }

        Monitor.Log($"Found target assembly: {target.FullName}", LogLevel.Info);

        InspectAssembly(target);
    }

    private void InspectAssembly(Assembly assembly)
    {
        Type[] types;

        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            types = ex.Types
                .Where(type => type is not null)
                .Cast<Type>()
                .ToArray();

            foreach (Exception? loaderException in ex.LoaderExceptions)
            {
                if (loaderException is not null)
                {
                    Monitor.Log(
                        $"Type loader warning: {loaderException.Message}",
                        LogLevel.Trace
                    );
                }
            }
        }
        catch (Exception ex)
        {
            Monitor.Log(
                $"Could not enumerate assembly types: {ex}",
                LogLevel.Error
            );
            return;
        }

        int loggedTypes = 0;
        const int maxTypesToLog = 80;

        foreach (Type type in types.OrderBy(
            type => type.FullName,
            StringComparer.Ordinal))
        {
            if (loggedTypes >= maxTypesToLog)
            {
                Monitor.Log(
                    $"Stopped after {maxTypesToLog} matching types.",
                    LogLevel.Warn
                );
                break;
            }

            List<string> memberLines = GetInterestingMembers(type);

            bool interestingType = InterestingNames.Any(keyword =>
                type.Name.Contains(
                    keyword,
                    StringComparison.OrdinalIgnoreCase
                ));

            if (!interestingType && memberLines.Count == 0)
                continue;

            loggedTypes++;

            Monitor.Log(
                $"TYPE: {type.FullName} | visibility={GetTypeVisibility(type)} | abstract={type.IsAbstract} | sealed={type.IsSealed}",
                LogLevel.Info
            );

            foreach (string line in memberLines)
                Monitor.Log($"  {line}", LogLevel.Info);
        }

        Monitor.Log(
            $"Reflection scan complete. Inspected {types.Length} types; logged {loggedTypes} relevant types. No Dynamic Shader methods or settings were modified.",
            LogLevel.Info
        );
    }

    private static List<string> GetInterestingMembers(Type type)
    {
        const BindingFlags flags =
            BindingFlags.Public |
            BindingFlags.NonPublic |
            BindingFlags.Instance |
            BindingFlags.Static |
            BindingFlags.DeclaredOnly;

        var lines = new List<string>();

        try
        {
            foreach (MethodInfo method in type.GetMethods(flags)
                .OrderBy(method => method.Name))
            {
                if (!IsInteresting(method.Name))
                    continue;

                string parameters = string.Join(
                    ", ",
                    method.GetParameters().Select(parameter =>
                        $"{FormatType(parameter.ParameterType)} {parameter.Name}")
                );

                lines.Add(
                    $"METHOD: {GetAccess(method)} " +
                    $"{(method.IsStatic ? "static " : "")}" +
                    $"{FormatType(method.ReturnType)} " +
                    $"{method.Name}({parameters})"
                );
            }

            foreach (PropertyInfo property in type.GetProperties(flags)
                .OrderBy(property => property.Name))
            {
                if (!IsInteresting(property.Name))
                    continue;

                MethodInfo? getter = property.GetGetMethod(true);
                MethodInfo? setter = property.GetSetMethod(true);

                lines.Add(
                    $"PROPERTY: {FormatType(property.PropertyType)} " +
                    $"{property.Name} " +
                    $"[get={FormatAccessor(getter)}, set={FormatAccessor(setter)}]"
                );
            }

            foreach (FieldInfo field in type.GetFields(flags)
                .OrderBy(field => field.Name))
            {
                if (!IsInteresting(field.Name))
                    continue;

                lines.Add(
                    $"FIELD: {GetAccess(field)} " +
                    $"{(field.IsStatic ? "static " : "")}" +
                    $"{FormatType(field.FieldType)} {field.Name}"
                );
            }

            foreach (EventInfo eventInfo in type.GetEvents(flags)
                .OrderBy(eventInfo => eventInfo.Name))
            {
                if (!IsInteresting(eventInfo.Name))
                    continue;

                lines.Add(
                    $"EVENT: {eventInfo.Name} " +
                    $"handler={FormatType(eventInfo.EventHandlerType ?? typeof(Delegate))}"
                );
            }
        }
        catch (Exception ex)
        {
            lines.Add(
                $"MEMBER ENUMERATION WARNING: {ex.GetType().Name}: {ex.Message}"
            );
        }

        return lines;
    }

    private static bool IsInteresting(string name)
    {
        return InterestingNames.Any(keyword =>
            name.Contains(keyword, StringComparison.OrdinalIgnoreCase));
    }

    private static string FormatAccessor(MethodInfo? method)
    {
        return method is null ? "none" : GetAccess(method);
    }

    private static string GetAccess(MethodBase method)
    {
        if (method.IsPublic) return "public";
        if (method.IsFamily) return "protected";
        if (method.IsAssembly) return "internal";
        if (method.IsPrivate) return "private";
        if (method.IsFamilyOrAssembly) return "protected internal";
        if (method.IsFamilyAndAssembly) return "private protected";

        return "unknown";
    }

    private static string GetAccess(FieldInfo field)
    {
        if (field.IsPublic) return "public";
        if (field.IsFamily) return "protected";
        if (field.IsAssembly) return "internal";
        if (field.IsPrivate) return "private";

        return "unknown";
    }

    private static string GetTypeVisibility(Type type)
    {
        if (type.IsPublic || type.IsNestedPublic) return "public";
        if (type.IsNestedFamily) return "protected";
        if (type.IsNotPublic || type.IsNestedAssembly) return "internal";
        if (type.IsNestedPrivate) return "private";

        return "other";
    }

    private static string FormatType(Type type)
    {
        if (type.IsByRef)
        {
            return $"{FormatType(type.GetElementType() ?? typeof(void))}&";
        }

        if (type.IsArray)
        {
            return $"{FormatType(type.GetElementType() ?? typeof(void))}[]";
        }

        if (!type.IsGenericType)
            return type.FullName ?? type.Name;

        string baseName =
            type.GetGenericTypeDefinition().FullName ?? type.Name;

        int tick = baseName.IndexOf('`');

        if (tick >= 0)
            baseName = baseName[..tick];

        string arguments = string.Join(
            ", ",
            type.GetGenericArguments().Select(FormatType)
        );

        return $"{baseName}<{arguments}>";
    }
}