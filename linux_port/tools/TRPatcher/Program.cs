// TRPatcher: rewrites Temple Run: Oz game assemblies so they run on the Linux Unity player.
//
// Usage: TRPatcher <refDir> <outDir> <LinuxShim.dll> [report.txt]
//   refDir  original (APK) game assemblies + Linux UnityEngine.dll, used for resolution
//   outDir  patched Assembly-CSharp*.dll and LinuxShim.dll are written here
//
// 1. Targeted body replacements (locale, DPI, keyboard input hooks).
// 2. Every remaining method that touches AndroidJava*/AndroidJNI* or a DllImport("__Internal")
//    is wrapped in try { ... } catch (Exception e) { LinuxPort.Log.Swallowed(e, name); return default; }
//    so the code before the Android call still runs and the failure stays local.
// Gameplay logic is otherwise left exactly as shipped in the input assemblies.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

internal static class Program
{
    private static TypeDefinition shimLog;
    private static TypeDefinition shimKeyboard;
    private static ModuleDefinition shimModule;
    private static readonly List<string> report = new List<string>();

    private static int Main(string[] args)
    {
        if (args.Length < 3)
        {
            Console.Error.WriteLine("usage: TRPatcher <refDir> <outDir> <LinuxShim.dll> [report.txt]");
            return 2;
        }
        string refDir = args[0], outDir = args[1], shimPath = args[2];
        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(refDir);
        resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(shimPath)));
        var rp = new ReaderParameters { AssemblyResolver = resolver, ReadingMode = ReadingMode.Immediate };

        ModuleDefinition shim = ModuleDefinition.ReadModule(shimPath, rp);
        shimLog = shim.GetType("LinuxPort.Log");
        shimKeyboard = shim.GetType("LinuxPort.KeyboardInput");
        shimModule = shim;

        Directory.CreateDirectory(outDir);
        foreach (string name in new[] { "Assembly-CSharp-firstpass.dll", "Assembly-CSharp.dll" })
        {
            ModuleDefinition mod = ModuleDefinition.ReadModule(Path.Combine(refDir, name), rp);
            report.Add("## " + name);
            if (name == "Assembly-CSharp.dll")
            {
                ApplyTargeted(mod);
            }
            else
            {
                ApplyTargetedFirstpass(mod);
            }
            WrapAndroidMethods(mod);
            RedirectCalls(mod);
            mod.Write(Path.Combine(outDir, name));
        }
        File.Copy(shimPath, Path.Combine(outDir, "LinuxShim.dll"), true);

        if (args.Length > 3)
        {
            File.WriteAllLines(args[3], report);
        }
        Console.WriteLine(string.Join(Environment.NewLine, report.Where(l => l.StartsWith("#") || l.StartsWith("targeted"))));
        Console.WriteLine($"wrapped {report.Count(l => l.StartsWith("wrap "))} methods");
        return 0;
    }

    // ---------------------------------------------------------------- targeted patches

    private static void ApplyTargeted(ModuleDefinition mod)
    {
        // Localization.InitLocale(): java.util.Locale.getDefault().getCountry() -> "US"
        MethodDefinition initLocale = Method(mod, "Localization", "InitLocale");
        FieldDefinition country = mod.GetType("Localization").Fields.First(f => f.Name == "mLocaleCountry");
        Replace(initLocale, il =>
        {
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldstr, "US");
            il.Emit(OpCodes.Stfld, country);
            il.Emit(OpCodes.Ret);
        });

        // UIManagerOz.GetAndroidDisplayDensityDPI(): Android DisplayMetrics -> 160 (mdpi baseline)
        Replace(Method(mod, "UIManagerOz", "GetAndroidDisplayDensityDPI"), il =>
        {
            il.Emit(OpCodes.Ldc_I4, 160);
            il.Emit(OpCodes.Ret);
        });

        // Values the Java activity used to supply (version string is parsed with int.Parse).
        ReturnString(mod, "SharingManagerBinding", "GetAndroidBundleVersion", "1.7.0");
        ReturnString(mod, "SharingManagerBinding", "GetAndroidBundleId", "com.disney.TempleRunOz.goo");
        ReturnString(mod, "SharingManagerBinding", "GetLocale", "en_US");

        // AndroidAdUtils.GetScreenDensity(): -> 1.0
        Replace(Method(mod, "AndroidAdUtils", "GetScreenDensity"), il =>
        {
            il.Emit(OpCodes.Ldc_R4, 1f);
            il.Emit(OpCodes.Ret);
        });

        // TouchInput.getAccelerometerForceX(): device tilt or Q/E keys
        MethodReference tiltX = mod.ImportReference(shimKeyboard.Methods.First(m => m.Name == "TiltX"));
        Replace(Method(mod, "TouchInput", "getAccelerometerForceX"), il =>
        {
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Call, tiltX);
            il.Emit(OpCodes.Ret);
        });

        // TouchInput.update(bool): result = KeyboardInput.AfterTouchUpdate(result, this, isIntroScene)
        MethodDefinition update = Method(mod, "TouchInput", "update");
        MethodReference after = mod.ImportReference(shimKeyboard.Methods.First(m => m.Name == "AfterTouchUpdate"));
        update.Body.SimplifyMacros();
        ILProcessor uil = update.Body.GetILProcessor();
        foreach (Instruction ret in update.Body.Instructions.Where(i => i.OpCode == OpCodes.Ret).ToList())
        {
            // Reuse the ret instruction object so branch targets stay valid.
            ret.OpCode = OpCodes.Ldarg_0;
            ret.Operand = null;
            Instruction a = uil.Create(OpCodes.Ldarg, update.Parameters[0]);
            Instruction b = uil.Create(OpCodes.Call, after);
            Instruction c = uil.Create(OpCodes.Ret);
            uil.InsertAfter(ret, a);
            uil.InsertAfter(a, b);
            uil.InsertAfter(b, c);
        }
        update.Body.OptimizeMacros();
        report.Add("targeted TouchInput::update (keyboard hook)");

        // GameController.Update(): LinuxPort.Runtime.Tick() first (perf log, prefs flush, F8 toggle).
        MethodDefinition gcUpdate = Method(mod, "GameController", "Update");
        MethodReference tick = mod.ImportReference(shimModule.GetType("LinuxPort.Runtime").Methods.First(m => m.Name == "Tick"));
        ILProcessor gil = gcUpdate.Body.GetILProcessor();
        gil.InsertBefore(gcUpdate.Body.Instructions[0], gil.Create(OpCodes.Call, tick));
        report.Add("targeted GameController::Update (runtime tick)");

    }

    private static void ApplyTargetedFirstpass(ModuleDefinition mod)
    {
        // Kochava analytics: Init_KV retries every 30 s and processQueue posts every queued event, each a
        // WWW thread. Offline, skip SDK start-up and event queueing entirely.
        MethodReference offline = mod.ImportReference(shimModule.GetType("LinuxPort.Net").Methods.First(m => m.Name == "Offline"));
        foreach (string name in new[] { "Start", "postEvent", "loadQueue", "saveQueue" })
        {
            ReturnIfOffline(Method(mod, "Kochava", name), offline);
        }
    }

    // Prefix a void method with: if (LinuxPort.Net.Offline()) return;
    private static void ReturnIfOffline(MethodDefinition m, MethodReference offline)
    {
        if (m.ReturnType.MetadataType != MetadataType.Void)
        {
            throw new Exception("ReturnIfOffline needs a void method: " + m.FullName);
        }
        ILProcessor il = m.Body.GetILProcessor();
        Instruction first = m.Body.Instructions[0];
        Instruction ret = il.Create(OpCodes.Ret);
        il.InsertBefore(first, il.Create(OpCodes.Call, offline));
        il.InsertBefore(first, il.Create(OpCodes.Brfalse, first));
        il.InsertBefore(first, ret);
        m.Body.OptimizeMacros();
        report.Add("targeted " + m.DeclaringType.FullName + "::" + m.Name + " (offline no-op)");
    }

    // ---------------------------------------------------------------- call redirection

    // (declaring type, method name) -> (shim type, shim method name). ".ctor" entries turn newobj into call.
    private static readonly (string Type, string Name, string ShimType, string ShimName)[] Redirects =
    {
        ("UnityEngine.WWW", ".ctor", "LinuxPort.Net", "Create"),
        ("UnityEngine.WWW", "LoadFromCacheOrDownload", "LinuxPort.Net", "LoadFromCacheOrDownload"),
        ("UnityEngine.PlayerPrefs", "SetInt", "LinuxPort.Prefs", "SetInt"),
        ("UnityEngine.PlayerPrefs", "SetFloat", "LinuxPort.Prefs", "SetFloat"),
        ("UnityEngine.PlayerPrefs", "SetString", "LinuxPort.Prefs", "SetString"),
        ("UnityEngine.PlayerPrefs", "DeleteKey", "LinuxPort.Prefs", "DeleteKey"),
        ("UnityEngine.PlayerPrefs", "DeleteAll", "LinuxPort.Prefs", "DeleteAll"),
        ("UnityEngine.PlayerPrefs", "Save", "LinuxPort.Prefs", "Save"),
        ("UnityEngine.Input", "GetAxis", "LinuxPort.InputAxis", "GetAxis"),
    };

    private static void RedirectCalls(ModuleDefinition mod)
    {
        var counts = new Dictionary<string, int>();
        foreach (TypeDefinition type in mod.GetTypes())
        {
            foreach (MethodDefinition m in type.Methods.Where(m => m.HasBody))
            {
                foreach (Instruction ins in m.Body.Instructions)
                {
                    if (!(ins.Operand is MethodReference mr) || (ins.OpCode != OpCodes.Call && ins.OpCode != OpCodes.Newobj))
                    {
                        continue;
                    }
                    var r = Redirects.FirstOrDefault(x => x.Type == mr.DeclaringType.FullName && x.Name == mr.Name);
                    if (r.Type == null)
                    {
                        continue;
                    }
                    string[] sig = mr.Parameters.Select(p => p.ParameterType.FullName).ToArray();
                    MethodDefinition target = shimModule.GetType(r.ShimType).Methods.FirstOrDefault(sm =>
                        sm.Name == r.ShimName && sm.IsStatic &&
                        sm.Parameters.Select(p => p.ParameterType.FullName).SequenceEqual(sig));
                    if (target == null)
                    {
                        throw new Exception($"no shim overload {r.ShimType}.{r.ShimName}({string.Join(", ", sig)}) for {m.FullName}");
                    }
                    ins.OpCode = OpCodes.Call;
                    ins.Operand = mod.ImportReference(target);
                    string key = $"{r.Type}::{r.Name}";
                    counts[key] = counts.TryGetValue(key, out int c) ? c + 1 : 1;
                }
            }
        }
        foreach (var kv in counts.OrderBy(k => k.Key))
        {
            report.Add($"targeted redirect {kv.Key} x{kv.Value}");
        }
    }

    private static MethodDefinition Method(ModuleDefinition mod, string type, string name)
    {
        TypeDefinition t = mod.GetType(type) ?? throw new Exception("type not found: " + type);
        return t.Methods.Single(m => m.Name == name);
    }

    private static void ReturnString(ModuleDefinition mod, string type, string name, string value)
    {
        Replace(Method(mod, type, name), il =>
        {
            il.Emit(OpCodes.Ldstr, value);
            il.Emit(OpCodes.Ret);
        });
    }

    private static void Replace(MethodDefinition m, Action<ILProcessor> emit)
    {
        MethodBody body = m.Body;
        body.Instructions.Clear();
        body.ExceptionHandlers.Clear();
        body.Variables.Clear();
        emit(body.GetILProcessor());
        report.Add("targeted " + m.DeclaringType.FullName + "::" + m.Name);
    }

    // ---------------------------------------------------------------- generic JNI wrapping

    private static void WrapAndroidMethods(ModuleDefinition mod)
    {
        TypeReference exType = new TypeReference("System", "Exception", mod, mod.TypeSystem.CoreLibrary);
        MethodReference swallowed = mod.ImportReference(shimLog.Methods.First(m => m.Name == "Swallowed"));
        foreach (TypeDefinition type in mod.GetTypes())
        {
            foreach (MethodDefinition m in type.Methods)
            {
                if (m.HasBody && ReferencesAndroid(m))
                {
                    Wrap(m, exType, swallowed);
                    report.Add("wrap " + type.FullName + "::" + m.Name);
                }
            }
        }
    }

    private static bool IsAndroidType(TypeReference t)
    {
        if (t == null)
        {
            return false;
        }
        string n = t.GetElementType().FullName;
        return n.StartsWith("UnityEngine.AndroidJ") || n.StartsWith("UnityEngine.AndroidInput");
    }

    private static bool ReferencesAndroid(MethodDefinition m)
    {
        foreach (Instruction ins in m.Body.Instructions)
        {
            switch (ins.Operand)
            {
                case MethodReference mr:
                    if (IsAndroidType(mr.DeclaringType))
                    {
                        return true;
                    }
                    MethodDefinition md = mr as MethodDefinition;
                    if (md != null && md.IsPInvokeImpl && md.PInvokeInfo?.Module?.Name == "__Internal")
                    {
                        return true;
                    }
                    break;
                case FieldReference fr:
                    if (IsAndroidType(fr.DeclaringType))
                    {
                        return true;
                    }
                    break;
                case TypeReference tr:
                    if (IsAndroidType(tr))
                    {
                        return true;
                    }
                    break;
            }
        }
        return false;
    }

    private static void Wrap(MethodDefinition m, TypeReference exType, MethodReference swallowed)
    {
        MethodBody body = m.Body;
        body.SimplifyMacros();
        body.InitLocals = true;
        ILProcessor il = body.GetILProcessor();
        bool isVoid = m.ReturnType.MetadataType == MetadataType.Void;

        VariableDefinition result = null;
        if (!isVoid)
        {
            result = new VariableDefinition(m.ReturnType);
            body.Variables.Add(result);
        }
        var exVar = new VariableDefinition(exType);
        body.Variables.Add(exVar);

        Instruction exit = isVoid ? il.Create(OpCodes.Ret) : il.Create(OpCodes.Ldloc, result);

        foreach (Instruction ins in body.Instructions.Where(i => i.OpCode == OpCodes.Ret).ToList())
        {
            if (isVoid)
            {
                ins.OpCode = OpCodes.Leave;
                ins.Operand = exit;
            }
            else
            {
                ins.OpCode = OpCodes.Stloc;
                ins.Operand = result;
                il.InsertAfter(ins, il.Create(OpCodes.Leave, exit));
            }
        }

        Instruction first = body.Instructions[0];
        Instruction handler = il.Create(OpCodes.Stloc, exVar);
        il.Append(handler);
        il.Append(il.Create(OpCodes.Ldloc, exVar));
        il.Append(il.Create(OpCodes.Ldstr, m.DeclaringType.FullName + "::" + m.Name));
        il.Append(il.Create(OpCodes.Call, swallowed));
        il.Append(il.Create(OpCodes.Leave, exit));
        il.Append(exit);
        if (!isVoid)
        {
            il.Append(il.Create(OpCodes.Ret));
        }

        body.ExceptionHandlers.Add(new ExceptionHandler(ExceptionHandlerType.Catch)
        {
            TryStart = first,
            TryEnd = handler,
            HandlerStart = handler,
            HandlerEnd = exit,
            CatchType = exType,
        });
        body.OptimizeMacros();
    }
}
