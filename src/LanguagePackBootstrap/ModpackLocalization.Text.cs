using System.Reflection;
using System.Reflection.Emit;
using System.Text.RegularExpressions;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace VscnLanguagePack;

public sealed partial class ModpackLocalization
{
    private static void PatchText(Harmony patcher, Type type, string name)
    {
        MethodBase target = name == ".ctor"
            ? AccessTools.GetDeclaredConstructors(type).Single(c => !c.IsStatic)
            : AccessTools.DeclaredMethod(type, name);
        patcher.Patch(target, transpiler: new HarmonyMethod(typeof(ModpackLocalization), nameof(TranslateText)));
    }

    private static string Localize(string original, string translation) =>
        Lang.CurrentLocale == "zh-cn" ? translation : original;

    private static string Display(string source, string id) =>
        Lang.CurrentLocale == "zh-cn" && source != null ? Catalog[id].Display.GetValueOrDefault(source, source) : source!;

    private static string[] DropdownLabels(string[] codes, string id)
    {
        if (Lang.CurrentLocale != "zh-cn") return codes;
        string prefix = id == "carried" ? "carried:type-" : "gunsofhistory:step-";
        return codes.Select(code => Lang.HasTranslation(prefix + code, false, false)
            ? Lang.GetUnformatted(prefix + code) : Display(code, id)).ToArray();
    }

    // The track count is also part of a network packet. Translate the suffix only at display time.
    private static string PlaybackMessage(string message)
    {
        if (Lang.CurrentLocale != "zh-cn" || string.IsNullOrEmpty(message)) return message;
        return message.EndsWith(" tracks)", StringComparison.Ordinal)
            ? Regex.Replace(message, @" \(\+(\d+) tracks\)$", "（另有 $1 条音轨）")
            : Display(message, "vsinstrumentsredux");
    }

    private static string TargetLabel(object type) => Display(type.ToString()!, "jaunt");

    private static string IngredientLabel(ItemStack stack) => Lang.CurrentLocale == "zh-cn"
        ? $"{stack.StackSize} × {stack.GetName()}" : stack.ToString();

    // Keep the original instructions (including branch labels). The locale check happens when
    // the UI runs, so changing language does not require reinstalling any of the patches.
    private static IEnumerable<CodeInstruction> TranslateText(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
    {
        string id = TargetMods[__originalMethod.DeclaringType!.FullName!];
        string method = __originalMethod.Name;
        var text = Catalog[id].Text;
        var code = instructions.ToList();
        int dropdownReads = 0;
        for (int i = 0; i < code.Count; i++)
        {
            var instruction = code[i];
            var call = instruction.operand as MethodInfo;
            var field = instruction.operand as FieldInfo;
            if (id == "vsinstrumentsredux" && call?.Name == "ShowChatMessage")
            {
                yield return CodeInstruction.Call(typeof(ModpackLocalization), nameof(PlaybackMessage)).MoveLabelsFrom(instruction);
            }
            if (id == "jaunt" && call is { Name: "AppendFormatted", IsGenericMethod: true } &&
                call.GetGenericArguments()[0] is { Name: "TargetType", IsEnum: true } target)
            {
                yield return new CodeInstruction(OpCodes.Box, target).MoveLabelsFrom(instruction);
                yield return CodeInstruction.Call(typeof(ModpackLocalization), nameof(TargetLabel));
                instruction.operand = call.GetGenericMethodDefinition().MakeGenericMethod(typeof(string));
            }
            if (id == "kevinsfurniture" && call?.Name == "ToString" && call.DeclaringType == typeof(object) &&
                code[i - 1].operand is LocalBuilder local && local.LocalType == typeof(ItemStack))
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = AccessTools.Method(typeof(ModpackLocalization), nameof(IngredientLabel));
            }
            yield return instruction;

            if (instruction.opcode == OpCodes.Ldstr && text.TryGetValue((string)instruction.operand, out var translation))
            {
                // The canvas and easel also pass "Name: " to Lang.Get on a separate path.
                if (id == "vintagecanvas" && instruction.OperandIs("Name: ") &&
                    code.ElementAtOrDefault(i + 2)?.operand is MethodInfo getter && getter.DeclaringType == typeof(Lang)) continue;
                yield return new CodeInstruction(OpCodes.Ldstr, translation);
                yield return CodeInstruction.Call(typeof(ModpackLocalization), nameof(Localize));
                continue;
            }

            // The dropdown uses the same array for codes and display names. Only clone the latter.
            if (method == "Compose" &&
                ((id == "gunsofhistory" && field?.Name is "Names" or "_steps" && ++dropdownReads == 2) ||
                 (id == "carried" && instruction.opcode == OpCodes.Ldloc_1 && code[i - 1].opcode == OpCodes.Ldloc_1)))
            {
                yield return new CodeInstruction(OpCodes.Ldstr, id);
                yield return CodeInstruction.Call(typeof(ModpackLocalization), nameof(DropdownLabels));
            }

            bool label = field?.Name == "Item1" && field.FieldType == typeof(string) &&
                field.DeclaringType?.GetGenericArguments().Length >= 3;
            bool display = id switch
            {
                "carried" => (label && method is "Compose" or "SetOffset") ||
                    (method == "UpdateStatus" && instruction.operand is "carrier" or "carried"),
                "commercially" or "kevinsfurniture" => call?.DeclaringType == typeof(bool) && call.Name == "ToString",
                "dynamicseasonaltemperature" => call?.Name == "GetIntensityLabel" ||
                    (method == "BuildForecastText" && instruction.opcode == OpCodes.Ldelem_Ref) ||
                    (field?.Name == "MicroClimateName" && code[i + 1].operand is MethodInfo { Name: "AppendFormatted" }),
                "gunsofhistory" => (method == "Compose" && label) ||
                    (method == "Show" && call?.DeclaringType == typeof(Dictionary<string, string>) && call.Name == "get_Item"),
                "vsinstrumentsredux" => (field?.Name == "Notice" && method == "OnClientReceivedBandNoticePacket") ||
                    (field?.Name == "currentSongName" && instruction.opcode == OpCodes.Ldfld),
                _ => false
            };
            if (display)
            {
                yield return new CodeInstruction(OpCodes.Ldstr, id);
                yield return CodeInstruction.Call(typeof(ModpackLocalization), nameof(Display));
            }
        }
    }
}
