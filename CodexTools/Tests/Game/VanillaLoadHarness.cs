using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

// Run in a separate .NET Framework process. Reflection-only loading resolves
// signatures without calling any game code or initializing engine singletons.
internal static class VanillaLoadHarness
{
    private static readonly Dictionary<string, string> Client = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    private static Assembly Resolve(object sender, ResolveEventArgs args)
    {
        var requested = new AssemblyName(args.Name);
        string file;
        if (Client.TryGetValue(requested.Name, out file))
            return Assembly.ReflectionOnlyLoadFrom(file);
        if (requested.Name == "mscorlib" || requested.Name == "netstandard" || requested.Name == "System" ||
            requested.Name.StartsWith("System.", StringComparison.Ordinal))
            return Assembly.ReflectionOnlyLoad(args.Name);
        throw new FileNotFoundException("Dependency outside vanilla fixture: " + requested.FullName);
    }

    private static int Main(string[] args)
    {
        try
        {
            foreach (string path in Directory.GetFiles(args[0], "*.dll", SearchOption.AllDirectories))
                Client.Add(AssemblyName.GetAssemblyName(path).Name, path);
            AppDomain.CurrentDomain.ReflectionOnlyAssemblyResolve += Resolve;
            var library = Assembly.ReflectionOnlyLoadFrom(args[1]);
            foreach (var name in library.GetReferencedAssemblies())
                Resolve(null, new ResolveEventArgs(name.FullName));
            Type[] types = library.GetTypes();
            Type module = library.GetType("BannerlordAnimationRender.SubModule", true);
            if (module.BaseType.FullName != "TaleWorlds.MountAndBlade.MBSubModuleBase" ||
                !module.IsPublic || module.IsAbstract || module.GetConstructor(Type.EmptyTypes) == null)
                throw new TypeLoadException("No public submodule entry point.");
            const BindingFlags flags = BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static |
                BindingFlags.Public | BindingFlags.NonPublic;
            int signatures = 0;
            foreach (var type in types)
            {
                type.GetInterfaces();
                foreach (var field in type.GetFields(flags)) { Require(field.FieldType); signatures++; }
                foreach (var ctor in type.GetConstructors(flags)) { ctor.GetParameters(); signatures++; }
                foreach (var method in type.GetMethods(flags))
                {
                    Require(method.ReturnType);
                    foreach (var parameter in method.GetParameters()) Require(parameter.ParameterType);
                    signatures++;
                }
            }
            Console.WriteLine("Vanilla CLR metadata load passed: {0} types and {1} member signatures.", types.Length, signatures);
            return 0;
        }
        catch (ReflectionTypeLoadException error)
        {
            foreach (var cause in error.LoaderExceptions) Console.Error.WriteLine(cause.Message);
            return 1;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    private static void Require(Type type)
    {
        if (type == null) throw new TypeLoadException("Missing signature type.");
    }
}
