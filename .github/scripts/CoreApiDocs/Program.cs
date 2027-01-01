// SPDX-License-Identifier: LicenseRef-WinFunan-Partial-1.1
using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text;
using System.Xml.Linq;
using ShotNoTrack.Core;

namespace CoreApiDocs;

internal static class Program
{
    private const string GithubUrl = "https://github.com/WinFunan/ShotNoTrack";
    private const string NamespaceName = "ShotNoTrack.Core";

    private static readonly Dictionary<string, XElement> XmlDocs = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> LinkTargets = new(StringComparer.Ordinal);
    private static readonly NullabilityInfoContext Nullability = new();
    private static readonly Dictionary<string, string> TypeAliases = new(StringComparer.Ordinal)
    {
        ["System.Void"] = "void",
        ["System.Boolean"] = "bool",
        ["System.Byte"] = "byte",
        ["System.SByte"] = "sbyte",
        ["System.Int16"] = "short",
        ["System.UInt16"] = "ushort",
        ["System.Int32"] = "int",
        ["System.UInt32"] = "uint",
        ["System.Int64"] = "long",
        ["System.UInt64"] = "ulong",
        ["System.Single"] = "float",
        ["System.Double"] = "double",
        ["System.Decimal"] = "decimal",
        ["System.Char"] = "char",
        ["System.String"] = "string",
        ["System.Object"] = "object",
        ["System.IntPtr"] = "nint",
        ["System.UIntPtr"] = "nuint",
    };

    public static int Main(string[] args)
    {
        var outputDir = Path.GetFullPath(args.Length > 0 ? args[0] : "docs");
        var assembly = typeof(Vault).Assembly;
        var xmlPath = Path.ChangeExtension(assembly.Location, ".xml");
        if (!File.Exists(xmlPath))
        {
            Console.Error.WriteLine($"XML documentation not found: {xmlPath}");
            return 1;
        }

        var xml = XDocument.Load(xmlPath);
        foreach (var member in xml.Descendants("member"))
        {
            var name = (string?)member.Attribute("name");
            if (!string.IsNullOrWhiteSpace(name))
            {
                XmlDocs[name] = member;
            }
        }

        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?.Split('+')[0] ?? "0.0.0";
        var types = assembly.GetExportedTypes()
            .Where(t => t.Namespace == NamespaceName && !t.IsNested)
            .OrderBy(t => t.Name, StringComparer.Ordinal)
            .Select(BuildTypeInfo)
            .ToList();

        foreach (var type in types)
        {
            LinkTargets[$"T:{type.Type.FullName}"] = $"{type.Slug}.html";
        }

        foreach (var type in types)
        {
            foreach (var member in type.Members)
            {
                if (!string.IsNullOrEmpty(member.XmlId))
                {
                    LinkTargets[member.XmlId] = $"{type.Slug}.html#{member.Anchor}";
                }
            }
        }

        foreach (var type in types)
        {
            RenderTypeDocumentation(type);
        }

        Directory.CreateDirectory(outputDir);
        var apiDir = Path.Combine(outputDir, "core-api");
        if (Directory.Exists(apiDir))
        {
            Directory.Delete(apiDir, true);
        }

        Directory.CreateDirectory(apiDir);
        var assetsDir = Path.Combine(outputDir, "assets");
        Directory.CreateDirectory(assetsDir);

        var repoRoot = Path.GetDirectoryName(outputDir) ?? outputDir;
        var iconSource = Path.Combine(repoRoot, "ShotNoTrack", "Assets", "Icon.png");
        if (File.Exists(iconSource))
        {
            File.Copy(iconSource, Path.Combine(assetsDir, "icon.png"), overwrite: true);
        }

        File.WriteAllText(Path.Combine(assetsDir, "site.css"), SiteCss, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(outputDir, ".nojekyll"), string.Empty, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(apiDir, "index.html"), RenderApiIndex(types, version), new UTF8Encoding(false));

        foreach (var type in types)
        {
            File.WriteAllText(Path.Combine(apiDir, $"{type.Slug}.html"), RenderTypePage(type, types), new UTF8Encoding(false));
        }

        var privacyZhPath = Path.Combine(repoRoot, "PRIVACY.md");
        var privacyEnPath = Path.Combine(repoRoot, "PRIVACY.en.md");
        var threatModelZhPath = Path.Combine(repoRoot, "THREAT_MODEL.md");
        var threatModelEnPath = Path.Combine(repoRoot, "THREAT_MODEL.en.md");
        if (!File.Exists(privacyZhPath) || !File.Exists(privacyEnPath))
        {
            Console.Error.WriteLine("Privacy policy sources (PRIVACY.md / PRIVACY.en.md) were not found.");
            return 1;
        }

        if (!File.Exists(threatModelZhPath) || !File.Exists(threatModelEnPath))
        {
            Console.Error.WriteLine("Threat model sources (THREAT_MODEL.md / THREAT_MODEL.en.md) were not found.");
            return 1;
        }

        File.WriteAllText(Path.Combine(outputDir, "privacy.html"), RenderPolicyPage(File.ReadAllText(privacyZhPath), chinese: true, PolicyPageKind.Privacy), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(outputDir, "privacy.en.html"), RenderPolicyPage(File.ReadAllText(privacyEnPath), chinese: false, PolicyPageKind.Privacy), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(outputDir, "threat-model.html"), RenderPolicyPage(File.ReadAllText(threatModelZhPath), chinese: true, PolicyPageKind.ThreatModel), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(outputDir, "threat-model.en.html"), RenderPolicyPage(File.ReadAllText(threatModelEnPath), chinese: false, PolicyPageKind.ThreatModel), new UTF8Encoding(false));

        var memberCount = types.Sum(t => t.Members.Count);
        Console.WriteLine($"Generated Core API documentation ({version}): {types.Count} types, {memberCount} members -> {apiDir}; privacy and threat-model pages -> {outputDir}");
        return 0;
    }

    private static TypeInfo BuildTypeInfo(Type type)
    {
        var isRecord = IsRecord(type);
        var primaryCtor = FindPrimaryConstructor(type);
        var info = new TypeInfo
        {
            Type = type,
            Slug = SanitizeSlug(type.Name),
            KindLabel = GetKindLabel(type, isRecord),
            Declaration = BuildTypeDeclaration(type, isRecord, primaryCtor),
            PrimaryConstructor = primaryCtor,
            Doc = GetXmlDoc($"T:{type.FullName}"),
        };

        var usedAnchors = new HashSet<string>(StringComparer.Ordinal);
        string NextAnchor(string baseAnchor)
        {
            var candidate = baseAnchor;
            var suffix = 2;
            while (!usedAnchors.Add(candidate))
            {
                candidate = $"{baseAnchor}-{suffix++}";
            }
            return candidate;
        }

        if (type.IsEnum)
        {
            foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
                         .OrderBy(f => Convert.ToDecimal(f.GetRawConstantValue(), CultureInfo.InvariantCulture)))
            {
                var xmlId = GetXmlMemberId(field);
                info.Members.Add(new MemberDoc
                {
                    Member = field,
                    Kind = "Value",
                    Name = field.Name,
                    Anchor = NextAnchor($"value-{SanitizeSlug(field.Name)}"),
                    XmlId = xmlId,
                    Signature = $"{field.Name} = {Convert.ToString(field.GetRawConstantValue(), CultureInfo.InvariantCulture)}",
                    Doc = GetXmlDoc(xmlId),
                });
            }
            return info;
        }

        foreach (var ctor in type.GetConstructors(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                     .OrderBy(c => c.MetadataToken))
        {
            if (primaryCtor is not null && ctor.MetadataToken == primaryCtor.MetadataToken)
            {
                continue;
            }

            if (ctor.GetParameters() is [var only] && only.ParameterType == type)
            {
                continue;
            }

            var xmlId = GetXmlMemberId(ctor);
            info.Members.Add(new MemberDoc
            {
                Member = ctor,
                Kind = "Constructor",
                Name = type.Name,
                Anchor = NextAnchor("ctor"),
                XmlId = xmlId,
                Signature = $"public {TypeName(type)}({FormatParameters(ctor.GetParameters())})",
                Doc = GetXmlDoc(xmlId),
            });
        }

        foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                     .OrderBy(f => f.MetadataToken))
        {
            if (field.IsSpecialName || field.Name.StartsWith('<') || IsCompilerGenerated(field))
            {
                continue;
            }

            var xmlId = GetXmlMemberId(field);
            info.Members.Add(new MemberDoc
            {
                Member = field,
                Kind = "Field",
                Name = field.Name,
                Anchor = NextAnchor($"field-{SanitizeSlug(field.Name)}"),
                XmlId = xmlId,
                Signature = BuildFieldSignature(field),
                Doc = GetXmlDoc(xmlId),
            });
        }

        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                     .OrderBy(p => p.MetadataToken))
        {
            if (property.GetIndexParameters().Length > 0 || property.Name == "EqualityContract" || property.Name.StartsWith('<') || IsCompilerGenerated(property))
            {
                continue;
            }

            var xmlId = GetXmlMemberId(property);
            info.Members.Add(new MemberDoc
            {
                Member = property,
                Kind = "Property",
                Name = property.Name,
                Anchor = NextAnchor($"prop-{SanitizeSlug(property.Name)}"),
                XmlId = xmlId,
                Signature = BuildPropertySignature(property),
                Doc = GetXmlDoc(xmlId),
            });
        }

        foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                     .OrderBy(m => m.MetadataToken))
        {
            if (method.IsSpecialName || method.Name.StartsWith('<') || IsCompilerGenerated(method))
            {
                continue;
            }

            if (isRecord && IsRecordBoilerplate(method))
            {
                continue;
            }

            var xmlId = GetXmlMemberId(method);
            info.Members.Add(new MemberDoc
            {
                Member = method,
                Kind = "Method",
                Name = method.Name,
                Anchor = NextAnchor($"method-{SanitizeSlug(method.Name)}"),
                XmlId = xmlId,
                Signature = BuildMethodSignature(method),
                Doc = GetXmlDoc(xmlId),
            });
        }

        foreach (var evt in type.GetEvents(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                     .OrderBy(e => e.MetadataToken))
        {
            if (evt.Name.StartsWith('<') || IsCompilerGenerated(evt))
            {
                continue;
            }

            var xmlId = GetXmlMemberId(evt);
            info.Members.Add(new MemberDoc
            {
                Member = evt,
                Kind = "Event",
                Name = evt.Name,
                Anchor = NextAnchor($"event-{SanitizeSlug(evt.Name)}"),
                XmlId = xmlId,
                Signature = $"public {(evt.AddMethod?.IsStatic == true ? "static " : string.Empty)}event {TypeName(evt.EventHandlerType!)} {evt.Name}",
                Doc = GetXmlDoc(xmlId),
            });
        }

        return info;
    }

    private static XElement? GetXmlDoc(string? xmlId)
        => xmlId is not null && XmlDocs.TryGetValue(xmlId, out var element) ? element : null;

    private static bool IsCompilerGenerated(MemberInfo member)
        => member.GetCustomAttributesData().Any(a => a.AttributeType.FullName == "System.Runtime.CompilerServices.CompilerGeneratedAttribute");

    private static bool IsRecord(Type type)
    {
        if (type.GetMethod("<Clone>$", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) is not null)
        {
            return true;
        }

        return type.IsValueType
            && (type.GetMethod("PrintMembers", BindingFlags.Instance | BindingFlags.NonPublic) is not null
                || type.GetMethod("PrintMembers", BindingFlags.Static | BindingFlags.NonPublic) is not null);
    }

    private static bool IsReadOnlyStruct(Type type)
        => type.IsValueType && type.GetCustomAttributesData().Any(a => a.AttributeType.FullName == "System.Runtime.CompilerServices.IsReadOnlyAttribute");

    private static bool IsRecordBoilerplate(MethodInfo method)
        => method.Name is "Equals" or "GetHashCode" or "ToString" or "Deconstruct" or "PrintMembers" or "<Clone>$";

    private static ConstructorInfo? FindPrimaryConstructor(Type type)
    {
        if (!IsRecord(type))
        {
            return null;
        }

        var properties = type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Select(p => p.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var ctor in type.GetConstructors(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                     .OrderByDescending(c => c.GetParameters().Length))
        {
            var parameters = ctor.GetParameters();
            if (parameters.Length == 0)
            {
                continue;
            }

            if (parameters.Length == 1 && parameters[0].ParameterType == type)
            {
                continue;
            }

            if (parameters.All(p => p.Name is not null && properties.Contains(p.Name)))
            {
                return ctor;
            }
        }

        return null;
    }

    private static string GetKindLabel(Type type, bool isRecord)
    {
        if (type.IsEnum)
        {
            return "Enum";
        }

        if (type.IsValueType)
        {
            return isRecord ? "Record struct" : "Struct";
        }

        if (isRecord)
        {
            return "Record";
        }

        if (type.IsAbstract && type.IsSealed)
        {
            return "Static class";
        }

        if (typeof(Exception).IsAssignableFrom(type))
        {
            return "Exception";
        }

        return type.IsAbstract ? "Abstract class" : type.IsSealed ? "Sealed class" : "Class";
    }

    private static string BuildTypeDeclaration(Type type, bool isRecord, ConstructorInfo? primaryCtor)
    {
        if (type.IsEnum)
        {
            var underlying = Enum.GetUnderlyingType(type);
            var flags = type.GetCustomAttributesData().Any(a => a.AttributeType.FullName == "System.FlagsAttribute")
                ? "[Flags]\n"
                : string.Empty;
            var suffix = underlying == typeof(int) ? string.Empty : $" : {TypeName(underlying)}";
            return $"{flags}public enum {TypeName(type)}{suffix}";
        }

        var sb = new StringBuilder("public ");
        if (isRecord)
        {
            if (type.IsValueType)
            {
                if (IsReadOnlyStruct(type))
                {
                    sb.Append("readonly ");
                }
                sb.Append("record struct ");
            }
            else
            {
                if (type.IsSealed)
                {
                    sb.Append("sealed ");
                }
                else if (type.IsAbstract)
                {
                    sb.Append("abstract ");
                }
                sb.Append("record ");
            }
        }
        else if (type.IsValueType)
        {
            sb.Append(IsReadOnlyStruct(type) ? "readonly struct " : "struct ");
        }
        else if (type.IsAbstract && type.IsSealed)
        {
            sb.Append("static class ");
        }
        else
        {
            if (type.IsAbstract)
            {
                sb.Append("abstract ");
            }
            else if (type.IsSealed)
            {
                sb.Append("sealed ");
            }
            sb.Append("class ");
        }

        sb.Append(TypeName(type));
        if (primaryCtor is not null)
        {
            sb.Append('(').Append(FormatParameters(primaryCtor.GetParameters())).Append(')');
        }

        var bases = new List<string>();
        if (type.BaseType is not null && type.BaseType != typeof(object) && type.BaseType != typeof(ValueType) && type.BaseType != typeof(Enum))
        {
            bases.Add(TypeName(type.BaseType));
        }

        if (!type.IsEnum)
        {
            bases.AddRange(type.GetInterfaces()
                .Where(i => !(i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEquatable<>) && i.GetGenericArguments()[0] == type))
                .Select(TypeName)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(n => n, StringComparer.Ordinal));
        }

        if (bases.Count > 0)
        {
            sb.Append(" : ").Append(string.Join(", ", bases));
        }

        return sb.ToString();
    }

    private static string BuildFieldSignature(FieldInfo field)
    {
        var sb = new StringBuilder("public ");
        if (field.IsLiteral)
        {
            sb.Append("const ");
        }
        else if (field.IsStatic)
        {
            sb.Append("static ");
        }

        if (field.IsInitOnly && !field.IsLiteral)
        {
            sb.Append("readonly ");
        }

        sb.Append(FormatType(field.FieldType, SafeNullability(() => Nullability.Create(field))));
        sb.Append(' ').Append(field.Name);
        if (field.IsLiteral && field.GetRawConstantValue() is { } value)
        {
            sb.Append(" = ").Append(FormatConstant(value, field.FieldType));
        }
        return sb.ToString();
    }

    private static string BuildPropertySignature(PropertyInfo property)
    {
        var sb = new StringBuilder("public ");
        var getter = property.GetMethod;
        var setter = property.SetMethod;
        if (getter?.IsStatic == true || setter?.IsStatic == true)
        {
            sb.Append("static ");
        }

        sb.Append(FormatType(property.PropertyType, SafeNullability(() => Nullability.Create(property))));
        sb.Append(' ').Append(property.Name);
        var hasPublicGetter = getter?.IsPublic == true;
        var hasPublicSetter = setter?.IsPublic == true;
        if (!hasPublicGetter && !hasPublicSetter)
        {
            sb.Append(" { }");
        }
        else if (hasPublicGetter && hasPublicSetter)
        {
            var setterKeyword = setter!.ReturnParameter.GetRequiredCustomModifiers()
                .Any(t => t.FullName == "System.Runtime.CompilerServices.IsExternalInit")
                ? "init"
                : "set";
            sb.Append(' ').Append($"{{ get; {setterKeyword}; }}");
        }
        else if (hasPublicGetter)
        {
            sb.Append(" { get; }");
        }
        else
        {
            sb.Append(" { set; }");
        }

        return sb.ToString();
    }

    private static string BuildMethodSignature(MethodInfo method)
    {
        var sb = new StringBuilder("public ");
        if (method.IsStatic)
        {
            sb.Append("static ");
        }
        else if (method.IsAbstract)
        {
            sb.Append("abstract ");
        }
        else if (method.IsVirtual && !method.IsFinal)
        {
            sb.Append("virtual ");
        }

        sb.Append(FormatType(method.ReturnType, SafeNullability(() => Nullability.Create(method.ReturnParameter))));
        sb.Append(' ').Append(method.Name);
        if (method.IsGenericMethod)
        {
            sb.Append('<').Append(string.Join(", ", method.GetGenericArguments().Select(a => a.Name))).Append('>');
        }

        sb.Append('(').Append(FormatParameters(method.GetParameters())).Append(')');
        return sb.ToString();
    }

    private static string FormatParameters(ParameterInfo[] parameters)
        => string.Join(", ", parameters.Select(FormatParameter));

    private static string FormatParameter(ParameterInfo parameter)
    {
        var type = parameter.ParameterType;
        var prefix = string.Empty;
        if (type.IsByRef)
        {
            prefix = parameter.IsOut ? "out " : parameter.IsIn ? "in " : "ref ";
            type = type.GetElementType()!;
        }

        if (parameter.GetCustomAttributesData().Any(a => a.AttributeType.FullName == "System.ParamArrayAttribute"))
        {
            prefix = "params ";
        }

        var nullability = SafeNullability(() => Nullability.Create(parameter));
        var sb = new StringBuilder();
        sb.Append(prefix).Append(FormatType(type, nullability)).Append(' ').Append(parameter.Name);
        if (parameter.HasDefaultValue)
        {
            sb.Append(" = ").Append(FormatDefaultValue(parameter));
        }
        return sb.ToString();
    }

    private static string FormatDefaultValue(ParameterInfo parameter)
    {
        var value = parameter.DefaultValue;
        if (value is null || value == DBNull.Value || value == Missing.Value)
        {
            return "null";
        }

        return FormatConstant(value, parameter.ParameterType);
    }

    private static string FormatConstant(object value, Type declaredType)
    {
        var type = Nullable.GetUnderlyingType(declaredType) ?? declaredType;
        if (type.IsEnum)
        {
            var name = Enum.GetName(type, value);
            return name is not null ? $"{TypeName(type)}.{name}" : Convert.ToString(value, CultureInfo.InvariantCulture) ?? "0";
        }

        return value switch
        {
            string s => $"\"{s.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"",
            char c => $"'{c}'",
            bool b => b ? "true" : "false",
            float f => f.ToString("R", CultureInfo.InvariantCulture) + "f",
            double d => d.ToString("R", CultureInfo.InvariantCulture),
            decimal m => m.ToString(CultureInfo.InvariantCulture) + "m",
            long l => l.ToString(CultureInfo.InvariantCulture) + "L",
            uint ui => ui.ToString(CultureInfo.InvariantCulture) + "u",
            ulong ul => ul.ToString(CultureInfo.InvariantCulture) + "UL",
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? "null",
        };
    }

    private static NullabilityInfo? SafeNullability(Func<NullabilityInfo> factory)
    {
        try
        {
            return factory();
        }
        catch
        {
            return null;
        }
    }

    private static string FormatType(Type type, NullabilityInfo? nullability = null)
    {
        if (type.IsByRef)
        {
            return FormatType(type.GetElementType()!, nullability);
        }

        if (type.IsArray)
        {
            var suffix = "[" + new string(',', type.GetArrayRank() - 1) + "]";
            var element = FormatType(type.GetElementType()!, nullability?.ElementType);
            return element + suffix + (IsNullableRef(nullability) ? "?" : string.Empty);
        }

        var nullableUnderlying = Nullable.GetUnderlyingType(type);
        if (nullableUnderlying is not null)
        {
            return FormatType(nullableUnderlying, nullability) + "?";
        }

        if (type.IsGenericParameter)
        {
            return type.Name;
        }

        if (type.IsGenericType)
        {
            var definition = type.GetGenericTypeDefinition();
            var name = SimpleTypeName(definition);
            var arguments = type.GetGenericArguments();
            var argumentNullability = nullability?.GenericTypeArguments;
            var formattedArgs = arguments.Select((arg, index) =>
                FormatType(arg, argumentNullability is not null && index < argumentNullability.Length ? argumentNullability[index] : null));
            var suffix = IsNullableRef(nullability) ? "?" : string.Empty;
            return $"{name}<{string.Join(", ", formattedArgs)}>{suffix}";
        }

        if (TypeAliases.TryGetValue(type.FullName ?? string.Empty, out var alias))
        {
            return alias;
        }

        return TypeName(type) + (IsNullableRef(nullability) ? "?" : string.Empty);
    }

    private static bool IsNullableRef(NullabilityInfo? nullability)
        => nullability?.ReadState == NullabilityState.Nullable && nullability.Type is not null && !nullability.Type.IsValueType;

    private static string TypeName(Type type)
    {
        if (type.IsGenericParameter)
        {
            return type.Name;
        }

        if (type.IsArray)
        {
            return TypeName(type.GetElementType()!) + "[" + new string(',', type.GetArrayRank() - 1) + "]";
        }

        if (type.IsGenericType)
        {
            var definition = type.GetGenericTypeDefinition();
            return $"{SimpleTypeName(definition)}<{string.Join(", ", type.GetGenericArguments().Select(TypeName))}>";
        }

        return SimpleTypeName(type);
    }

    private static string SimpleTypeName(Type type)
    {
        if (TypeAliases.TryGetValue(type.FullName ?? string.Empty, out var alias))
        {
            return alias;
        }

        var name = type.Name;
        var tick = name.IndexOf('`');
        return tick >= 0 ? name[..tick] : name;
    }

    private static string? GetXmlMemberId(MemberInfo member)
    {
        var declaring = XmlTypeName(member.DeclaringType!);
        return member switch
        {
            ConstructorInfo ctor => XmlMethodId(declaring, "#ctor", ctor.GetParameters()),
            MethodInfo method => XmlMethodId(declaring, XmlMethodName(method), method.GetParameters()),
            PropertyInfo property => property.GetIndexParameters().Length > 0
                ? $"P:{declaring}.{property.Name}({FormatXmlParameters(property.GetIndexParameters())})"
                : $"P:{declaring}.{property.Name}",
            FieldInfo field => $"F:{declaring}.{field.Name}",
            EventInfo evt => $"E:{declaring}.{evt.Name}",
            _ => null,
        };
    }

    private static string XmlMethodId(string declaringType, string methodName, ParameterInfo[] parameters)
    {
        var formatted = FormatXmlParameters(parameters);
        return formatted.Length == 0
            ? $"M:{declaringType}.{methodName}"
            : $"M:{declaringType}.{methodName}({formatted})";
    }

    private static string XmlMethodName(MethodInfo method)
    {
        var name = method.Name;
        if (method.IsGenericMethod)
        {
            name += "``" + method.GetGenericArguments().Length.ToString(CultureInfo.InvariantCulture);
        }
        return name;
    }

    private static string FormatXmlParameters(ParameterInfo[] parameters)
        => string.Join(",", parameters.Select(p => XmlTypeName(p.ParameterType)));

    private static string XmlTypeName(Type type)
    {
        if (type.IsGenericParameter)
        {
            return (type.DeclaringMethod is not null ? "``" : "`") + type.GenericParameterPosition.ToString(CultureInfo.InvariantCulture);
        }

        if (type.IsByRef)
        {
            return XmlTypeName(type.GetElementType()!) + "@";
        }

        if (type.IsPointer)
        {
            return XmlTypeName(type.GetElementType()!) + "*";
        }

        if (type.IsArray)
        {
            return XmlTypeName(type.GetElementType()!) + "[" + new string(',', type.GetArrayRank() - 1) + "]";
        }

        if (type.IsGenericType)
        {
            var definition = type.GetGenericTypeDefinition();
            var name = (definition.FullName ?? definition.Name).Replace('+', '.');
            return name + "{" + string.Join(",", type.GetGenericArguments().Select(XmlTypeName)) + "}";
        }

        return (type.FullName ?? type.Name).Replace('+', '.');
    }

    private static string SanitizeSlug(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            if (char.IsLetterOrDigit(c) || c is '_' or '-' or '.')
            {
                sb.Append(c);
            }
            else
            {
                sb.Append('-');
            }
        }
        return sb.Length == 0 ? "type" : sb.ToString();
    }

    private static void RenderTypeDocumentation(TypeInfo info)
    {
        info.SummaryHtml = RenderDocBlocks(info.Doc?.Element("summary"), "No XML documentation comment is available for this type.");
        info.RemarksHtml = RenderDocBlocks(info.Doc?.Element("remarks"));
        foreach (var member in info.Members)
        {
            RenderMemberDocumentation(member);
        }
    }

    private static void RenderMemberDocumentation(MemberDoc member)
    {
        member.SummaryHtml = RenderDocBlocks(member.Doc?.Element("summary"));
        member.ReturnsHtml = RenderDocBlocks(member.Doc?.Element("returns"));
        member.RemarksHtml = RenderDocBlocks(member.Doc?.Element("remarks"));
        member.ValueHtml = RenderDocBlocks(member.Doc?.Element("value"));
        member.ExampleHtml = RenderDocBlocks(member.Doc?.Element("example"));
        if (member.Doc is null)
        {
            return;
        }

        member.ParamDocs = member.Doc.Elements("param")
            .Select(e => (Name: (string?)e.Attribute("name"), Html: RenderInlineNodes(e.Nodes())))
            .Where(e => !string.IsNullOrWhiteSpace(e.Name))
            .ToDictionary(e => e.Name!, e => e.Html, StringComparer.Ordinal);
        member.ExceptionDocs = member.Doc.Elements("exception")
            .Select(e => (Cref: (string?)e.Attribute("cref"), Html: RenderInlineNodes(e.Nodes())))
            .Where(e => !string.IsNullOrWhiteSpace(e.Cref))
            .Select(e => (e.Cref!, e.Html))
            .ToList();
    }

    private static string RenderDocBlocks(XElement? element, string? fallbackHtml = null)
    {
        if (element is null)
        {
            return fallbackHtml ?? string.Empty;
        }

        var sb = new StringBuilder();
        var inline = new List<XNode>();
        void Flush()
        {
            if (inline.Any(n => n is not XText text || !string.IsNullOrWhiteSpace(text.Value)))
            {
                sb.Append("<p>").Append(RenderInlineNodes(inline)).Append("</p>");
            }
            inline.Clear();
        }

        foreach (var node in element.Nodes())
        {
            if (node is XElement e && IsBlockElement(e))
            {
                Flush();
                sb.Append(RenderBlockElement(e));
            }
            else
            {
                inline.Add(node);
            }
        }

        Flush();
        return sb.Length == 0 ? fallbackHtml ?? string.Empty : sb.ToString();
    }

    private static bool IsBlockElement(XElement element)
        => element.Name.LocalName is "para" or "list" or "code" or "pre" or "example" or "codeblock";

    private static string RenderBlockElement(XElement element)
    {
        switch (element.Name.LocalName)
        {
            case "para":
                return "<p>" + RenderInlineNodes(element.Nodes()) + "</p>";
            case "list":
            {
                var isOrdered = string.Equals((string?)element.Attribute("type"), "number", StringComparison.OrdinalIgnoreCase);
                var tag = isOrdered ? "ol" : "ul";
                var sb = new StringBuilder($"<{tag}>");
                foreach (var item in element.Elements("item"))
                {
                    var term = item.Element("term");
                    var description = item.Element("description");
                    sb.Append("<li>");
                    if (term is not null)
                    {
                        sb.Append("<strong>").Append(RenderInlineNodes(term.Nodes())).Append("</strong>");
                        if (description is not null)
                        {
                            sb.Append(" — ");
                        }
                    }
                    if (description is not null)
                    {
                        sb.Append(RenderInlineNodes(description.Nodes()));
                    }
                    else if (term is null)
                    {
                        sb.Append(RenderInlineNodes(item.Nodes()));
                    }
                    sb.Append("</li>");
                }
                sb.Append($"</{tag}>");
                return sb.ToString();
            }
            case "code":
            case "pre":
            case "codeblock":
                return "<pre class=\"doc-code\"><code>" + HtmlEncode(Dedent(element.Value)) + "</code></pre>";
            case "example":
                return "<div class=\"doc-example\">" + RenderDocBlocks(element) + "</div>";
            default:
                return "<p>" + RenderInlineNodes(element.Nodes()) + "</p>";
        }
    }

    private static string RenderInlineNodes(IEnumerable<XNode> nodes)
    {
        var sb = new StringBuilder();
        foreach (var node in nodes)
        {
            switch (node)
            {
                case XText text:
                    sb.Append(HtmlEncode(text.Value));
                    break;
                case XElement element:
                    sb.Append(RenderInlineElement(element));
                    break;
            }
        }
        return sb.ToString();
    }

    private static string RenderInlineElement(XElement element)
    {
        switch (element.Name.LocalName)
        {
            case "see":
            case "seealso":
                return RenderSee(element);
            case "paramref":
            case "typeparamref":
                return "<code>" + HtmlEncode((string?)element.Attribute("name") ?? string.Empty) + "</code>";
            case "c":
                return "<code>" + HtmlEncode(element.Value) + "</code>";
            case "b":
            case "strong":
                return "<strong>" + RenderInlineNodes(element.Nodes()) + "</strong>";
            case "i":
            case "em":
                return "<em>" + RenderInlineNodes(element.Nodes()) + "</em>";
            case "br":
                return "<br>";
            case "a":
            {
                var href = (string?)element.Attribute("href");
                var inner = element.Nodes().Any() ? RenderInlineNodes(element.Nodes()) : HtmlEncode(href ?? string.Empty);
                return href is not null ? $"<a href=\"{HtmlEncode(href)}\">{inner}</a>" : inner;
            }
            case "para":
                return RenderInlineNodes(element.Nodes());
            default:
                return RenderInlineNodes(element.Nodes());
        }
    }

    private static string RenderSee(XElement element)
    {
        var langword = (string?)element.Attribute("langword");
        if (!string.IsNullOrWhiteSpace(langword))
        {
            return "<code>" + HtmlEncode(langword) + "</code>";
        }

        var href = (string?)element.Attribute("href");
        if (!string.IsNullOrWhiteSpace(href))
        {
            var inner = element.Nodes().Any() ? RenderInlineNodes(element.Nodes()) : HtmlEncode(href);
            return $"<a href=\"{HtmlEncode(href)}\">{inner}</a>";
        }

        var cref = (string?)element.Attribute("cref");
        if (!string.IsNullOrWhiteSpace(cref))
        {
            var label = HtmlEncode(DisplayNameForCref(cref));
            var target = ResolveCref(cref);
            return target is not null
                ? $"<a href=\"{HtmlEncode(target)}\"><code>{label}</code></a>"
                : $"<code>{label}</code>";
        }

        return element.Nodes().Any() ? RenderInlineNodes(element.Nodes()) : string.Empty;
    }

    private static string? ResolveCref(string cref)
    {
        if (LinkTargets.TryGetValue(cref, out var target))
        {
            return target;
        }

        if (cref.StartsWith("T:System.", StringComparison.Ordinal))
        {
            return "https://learn.microsoft.com/dotnet/api/" + cref[2..].ToLowerInvariant();
        }

        return null;
    }

    private static string DisplayNameForCref(string cref)
    {
        var value = cref.Trim();
        if (value.Length > 2 && value[1] == ':')
        {
            value = value[2..];
        }

        var parameterStart = value.IndexOf('(');
        if (parameterStart >= 0)
        {
            value = value[..parameterStart];
        }

        if (value.EndsWith(".#ctor", StringComparison.Ordinal))
        {
            value = value[..^6];
        }

        var lastDot = value.LastIndexOf('.');
        var name = lastDot >= 0 ? value[(lastDot + 1)..] : value;
        var tick = name.IndexOf('`');
        return tick >= 0 ? name[..tick] : name;
    }

    private static string Dedent(string text)
    {
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').ToList();
        while (lines.Count > 0 && string.IsNullOrWhiteSpace(lines[0]))
        {
            lines.RemoveAt(0);
        }
        while (lines.Count > 0 && string.IsNullOrWhiteSpace(lines[^1]))
        {
            lines.RemoveAt(lines.Count - 1);
        }

        var indents = lines.Where(l => !string.IsNullOrWhiteSpace(l))
            .Select(l => l.TakeWhile(char.IsWhiteSpace).Count())
            .ToList();
        var common = indents.Count > 0 ? indents.Min() : 0;
        return string.Join("\n", lines.Select(l => l.Length >= common ? l[common..] : l));
    }

    private static string HtmlEncode(string value) => WebUtility.HtmlEncode(value);

    private static string RenderMemberTable(TypeInfo type, string kind, string title, string emptyId)
    {
        var members = type.Members.Where(m => m.Kind == kind).ToList();
        if (members.Count == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        sb.Append($"<section class=\"member-section\" id=\"{emptyId}\">");
        sb.Append($"<h2>{HtmlEncode(title)}</h2>");
        sb.Append("<div class=\"table-wrap\"><table class=\"member-table\"><thead><tr><th>Name</th><th>Signature</th><th>Description</th></tr></thead><tbody>");
        foreach (var member in members)
        {
            sb.Append($"<tr id=\"{HtmlEncode(member.Anchor)}\">");
            sb.Append($"<td><a class=\"member-anchor\" href=\"#{HtmlEncode(member.Anchor)}\"><code>{HtmlEncode(member.Name)}</code></a></td>");
            sb.Append($"<td><pre class=\"table-signature\"><code>{HtmlEncode(member.Signature)}</code></pre></td>");
            sb.Append($"<td><div class=\"doc doc-compact\">{member.SummaryHtml}</div></td>");
            sb.Append("</tr>");
        }
        sb.Append("</tbody></table></div></section>");
        return sb.ToString();
    }

    private static string RenderMemberCards(TypeInfo type, string kind, string title, string id)
    {
        var members = type.Members.Where(m => m.Kind == kind).ToList();
        if (members.Count == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        sb.Append($"<section class=\"member-section\" id=\"{id}\">");
        sb.Append($"<h2>{HtmlEncode(title)}</h2>");
        foreach (var member in members)
        {
            sb.Append($"<article class=\"member\" id=\"{HtmlEncode(member.Anchor)}\">");
            sb.Append($"<div class=\"member-head\"><span class=\"member-kind\">{HtmlEncode(member.Kind)}</span><span class=\"member-name\">{HtmlEncode(member.Name)}</span></div>");
            sb.Append($"<pre class=\"member-signature\"><code>{HtmlEncode(member.Signature)}</code></pre>");
            if (!string.IsNullOrWhiteSpace(member.SummaryHtml))
            {
                sb.Append($"<div class=\"doc\">{member.SummaryHtml}</div>");
            }

            var parameters = member.Member switch
            {
                MethodBase methodBase => methodBase.GetParameters(),
                _ => Array.Empty<ParameterInfo>(),
            };
            if (parameters.Length > 0)
            {
                sb.Append("<div class=\"member-block\"><h3>Parameters</h3><div class=\"table-wrap\"><table class=\"params-table\"><thead><tr><th>Name</th><th>Type</th><th>Description</th></tr></thead><tbody>");
                foreach (var parameter in parameters)
                {
                    var description = parameter.Name is not null && member.ParamDocs.TryGetValue(parameter.Name, out var doc)
                        ? doc
                        : string.Empty;
                    sb.Append("<tr>");
                    sb.Append($"<td><code>{HtmlEncode(parameter.Name ?? string.Empty)}</code></td>");
                    sb.Append($"<td><code>{HtmlEncode(FormatParameterTypeOnly(parameter))}</code></td>");
                    sb.Append($"<td>{description}</td>");
                    sb.Append("</tr>");
                }
                sb.Append("</tbody></table></div></div>");
            }

            if (!string.IsNullOrWhiteSpace(member.ReturnsHtml))
            {
                sb.Append("<div class=\"member-block\"><h3>Returns</h3><div class=\"doc\">").Append(member.ReturnsHtml).Append("</div></div>");
            }

            if (!string.IsNullOrWhiteSpace(member.ValueHtml))
            {
                sb.Append("<div class=\"member-block\"><h3>Value</h3><div class=\"doc\">").Append(member.ValueHtml).Append("</div></div>");
            }

            if (!string.IsNullOrWhiteSpace(member.RemarksHtml))
            {
                sb.Append("<div class=\"member-block\"><h3>Remarks</h3><div class=\"doc\">").Append(member.RemarksHtml).Append("</div></div>");
            }

            if (!string.IsNullOrWhiteSpace(member.ExampleHtml))
            {
                sb.Append("<div class=\"member-block\"><h3>Example</h3><div class=\"doc\">").Append(member.ExampleHtml).Append("</div></div>");
            }

            if (member.ExceptionDocs.Count > 0)
            {
                sb.Append("<div class=\"member-block\"><h3>Exceptions</h3><ul class=\"exception-list\">");
                foreach (var (cref, html) in member.ExceptionDocs)
                {
                    var target = ResolveCref(cref);
                    var label = HtmlEncode(DisplayNameForCref(cref));
                    var nameHtml = target is not null
                        ? $"<a href=\"{HtmlEncode(target)}\"><code>{label}</code></a>"
                        : $"<code>{label}</code>";
                    sb.Append($"<li>{nameHtml} — {html}</li>");
                }
                sb.Append("</ul></div>");
            }

            sb.Append("</article>");
        }
        sb.Append("</section>");
        return sb.ToString();
    }

    private static string FormatParameterTypeOnly(ParameterInfo parameter)
    {
        var type = parameter.ParameterType;
        if (type.IsByRef)
        {
            type = type.GetElementType()!;
        }
        return FormatType(type, SafeNullability(() => Nullability.Create(parameter))) + (parameter.HasDefaultValue ? " = " + FormatDefaultValue(parameter) : string.Empty);
    }

    private static string RenderHeader(string title, string description, string rootPrefix)
    {
        var sb = new StringBuilder();
        sb.Append("<!doctype html>\n<html lang=\"en\">\n<head>\n");
        sb.Append("<meta charset=\"utf-8\">\n<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n");
        sb.Append($"<title>{HtmlEncode(title)}</title>\n");
        sb.Append($"<meta name=\"description\" content=\"{HtmlEncode(description)}\">\n");
        sb.Append($"<link rel=\"icon\" href=\"{rootPrefix}assets/icon.png\" type=\"image/png\">\n");
        sb.Append($"<link rel=\"stylesheet\" href=\"{rootPrefix}assets/site.css\">\n");
        sb.Append("</head>\n<body>\n<a class=\"skip-link\" href=\"#main\">Skip to content</a>\n");
        sb.Append("<header class=\"site-header\">\n<div class=\"header-inner\">\n");
        sb.Append($"<a class=\"brand\" href=\"{rootPrefix}index.html\"><img src=\"{rootPrefix}assets/icon.png\" alt=\"\" width=\"30\" height=\"30\"><span>Shot No Track</span></a>\n");
        sb.Append("<nav class=\"top-nav\" aria-label=\"Primary\">");
        sb.Append($"<a href=\"{rootPrefix}index.html?lang=en\">Home</a>");
        sb.Append($"<a href=\"{rootPrefix}privacy.en.html\">Privacy</a>");
        sb.Append($"<a href=\"{rootPrefix}threat-model.en.html\">Threat Model</a>");
        sb.Append($"<a href=\"{rootPrefix}core-api/index.html\">Core API</a>");
        sb.Append($"<a href=\"{GithubUrl}\">GitHub</a>");
        sb.Append($"<a href=\"{GithubUrl}/blob/main/LICENSE\">License</a>");
        sb.Append("</nav>\n</div>\n</header>\n");
        return sb.ToString();
    }

    private static string RenderFooter()
        => "<footer class=\"site-footer\"><div class=\"footer-inner\"><span>Shot No Track Core API · <code>LGPL-3.0-or-later</code> · Experimental preview, not independently security-audited.</span><span><a href=\"" + GithubUrl + "\">Source on GitHub</a></span></div></footer>\n";

    private static string RenderSidebar(IReadOnlyList<TypeInfo> types, string? activeSlug)
    {
        var sb = new StringBuilder();
        sb.Append("<aside class=\"sidebar\" aria-label=\"Core API navigation\">");
        sb.Append("<a class=\"sidebar-home\" href=\"../index.html?lang=en\">← Home</a>");
        sb.Append("<a class=\"sidebar-title\" href=\"index.html\">ShotNoTrack.Core</a>");
        sb.Append("<div class=\"sidebar-label\">API Reference</div>");
        sb.Append("<ul class=\"type-nav\">");
        foreach (var type in types)
        {
            var active = type.Slug == activeSlug ? " class=\"active\" aria-current=\"page\"" : string.Empty;
            sb.Append($"<li><a{active} href=\"{HtmlEncode(type.Slug)}.html\"><span>{HtmlEncode(type.Name)}</span><span class=\"kind-mini\">{HtmlEncode(type.KindLabel)}</span></a></li>");
        }
        sb.Append("</ul></aside>");
        return sb.ToString();
    }

    private enum PolicyPageKind
    {
        Privacy,
        ThreatModel,
    }

    private static string RenderPolicyPage(string markdown, bool chinese, PolicyPageKind kind)
    {
        var language = chinese ? "zh-CN" : "en";
        var isThreatModel = kind == PolicyPageKind.ThreatModel;
        var title = isThreatModel
            ? (chinese ? "威胁模型 — Shot No Track" : "Threat Model — Shot No Track")
            : (chinese ? "隐私政策 — Shot No Track" : "Privacy Policy — Shot No Track");
        var description = isThreatModel
            ? (chinese
                ? "Shot No Track 威胁模型与缓解措施：安全目标、威胁边界、残余风险和后续技术设计。"
                : "Shot No Track threat model and mitigations: security goals, threat boundaries, residual risks, and future technical design.")
            : (chinese
                ? "Shot No Track 隐私政策：本地优先的隐私相机与加密存储。"
                : "Shot No Track privacy policy for the local-first privacy camera and encrypted vault.");
        var privacyCurrent = !isThreatModel ? " aria-current=\"page\"" : string.Empty;
        var threatCurrent = isThreatModel ? " aria-current=\"page\"" : string.Empty;
        var languageSwitchHref = isThreatModel
            ? (chinese ? "threat-model.en.html" : "threat-model.html")
            : (chinese ? "privacy.en.html" : "privacy.html");
        var sb = new StringBuilder();
        sb.Append("<!doctype html>\n<html lang=\"").Append(language).Append("\">\n<head>\n");
        sb.Append("<meta charset=\"utf-8\">\n<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n");
        sb.Append($"<title>{HtmlEncode(title)}</title>\n");
        sb.Append($"<meta name=\"description\" content=\"{HtmlEncode(description)}\">\n");
        sb.Append("<link rel=\"icon\" href=\"assets/icon.png\" type=\"image/png\">\n");
        sb.Append("<link rel=\"stylesheet\" href=\"assets/site.css\">\n");
        sb.Append("<link rel=\"stylesheet\" href=\"assets/product.css\">\n");
        sb.Append("</head>\n<body>\n");
        sb.Append(chinese ? "<a class=\"skip-link\" href=\"#main\">跳到正文</a>\n" : "<a class=\"skip-link\" href=\"#main\">Skip to content</a>\n");
        sb.Append("<header class=\"site-header\">\n<div class=\"header-inner\">\n");
        sb.Append($"<a class=\"brand\" href=\"index.html\"><img src=\"assets/icon.png\" alt=\"\" width=\"30\" height=\"30\"><span>Shot No Track</span></a>\n");
        sb.Append("<nav class=\"top-nav\" aria-label=\"Primary\">");
        if (chinese)
        {
            sb.Append("<a href=\"index.html\">首页</a><a href=\"index.html#features\">功能</a><a href=\"index.html#screenshots\">截图</a><a href=\"index.html#download\">下载</a>");
            sb.Append($"<a href=\"privacy.html\"{privacyCurrent}>隐私政策</a>");
            sb.Append($"<a href=\"threat-model.html\"{threatCurrent}>威胁模型</a>");
            sb.Append($"<a href=\"core-api/index.html\">Core API</a><a href=\"{GithubUrl}\">GitHub</a>");
            sb.Append($"<a class=\"lang-switch\" href=\"{languageSwitchHref}\" lang=\"en\">English</a>");
        }
        else
        {
            sb.Append("<a href=\"index.html?lang=en\">Home</a><a href=\"index.html?lang=en#features-en\">Features</a><a href=\"index.html?lang=en#screenshots-en\">Screenshots</a><a href=\"index.html?lang=en#download-en\">Download</a>");
            sb.Append($"<a href=\"privacy.en.html\"{privacyCurrent}>Privacy</a>");
            sb.Append($"<a href=\"threat-model.en.html\"{threatCurrent}>Threat Model</a>");
            sb.Append($"<a href=\"core-api/index.html\">Core API</a><a href=\"{GithubUrl}\">GitHub</a>");
            sb.Append($"<a class=\"lang-switch\" href=\"{languageSwitchHref}\" lang=\"zh-CN\">简体中文</a>");
        }
        sb.Append("</nav>\n</div>\n</header>\n");
        sb.Append("<main id=\"main\" class=\"policy-page\">\n<article class=\"policy panel\">\n");
        sb.Append(RenderPolicyMarkdown(markdown));
        sb.Append("</article>\n</main>\n");
        sb.Append(chinese
            ? "<footer class=\"site-footer\"><div class=\"footer-inner\"><span>Shot No Track · 早期预览，尚未经过独立安全审计。</span><span><a href=\"https://github.com/WinFunan/ShotNoTrack\">GitHub</a> · <a href=\"index.html\">返回首页</a></span></div></footer>\n"
            : "<footer class=\"site-footer\"><div class=\"footer-inner\"><span>Shot No Track · Early preview, not independently security-audited.</span><span><a href=\"https://github.com/WinFunan/ShotNoTrack\">GitHub</a> · <a href=\"index.html?lang=en\">Back to home</a></span></div></footer>\n");
        sb.Append("</body>\n</html>\n");
        return sb.ToString();
    }

    private static string RenderPolicyMarkdown(string markdown)
    {
        var lines = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        var sb = new StringBuilder();
        var i = 0;
        while (i < lines.Length)
        {
            var rawLine = lines[i];
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                i++;
                continue;
            }

            if (line.StartsWith("```", StringComparison.Ordinal))
            {
                i++;
                var codeLines = new List<string>();
                while (i < lines.Length &&
                       !lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal))
                {
                    codeLines.Add(lines[i]);
                    i++;
                }

                if (i < lines.Length)
                {
                    i++;
                }

                sb.Append("<pre class=\"code-block\"><code>")
                    .Append(HtmlEncode(string.Join("\n", codeLines)))
                    .Append("</code></pre>\n");
                continue;
            }

            if (line is "---" or "***" or "___")
            {
                sb.Append("<hr>\n");
                i++;
                continue;
            }

            if (IsTableStart(lines, i))
            {
                var headerCells = SplitTableRow(lines[i]);
                i += 2;
                var rows = new List<List<string>>();
                while (i < lines.Length && lines[i].TrimStart().StartsWith("|", StringComparison.Ordinal))
                {
                    rows.Add(SplitTableRow(lines[i]));
                    i++;
                }

                RenderPolicyTable(sb, headerCells, rows);
                continue;
            }

            if (line.StartsWith(">", StringComparison.Ordinal))
            {
                var quoteLines = new List<string>();
                while (i < lines.Length && lines[i].TrimStart().StartsWith(">", StringComparison.Ordinal))
                {
                    var quote = lines[i].TrimStart()[1..];
                    if (quote.StartsWith(' '))
                    {
                        quote = quote[1..];
                    }

                    quoteLines.Add(quote.Trim());
                    i++;
                }

                sb.Append("<blockquote><p>")
                    .Append(RenderInlineMarkdown(string.Join(" ", quoteLines)))
                    .Append("</p></blockquote>\n");
                continue;
            }

            if (TryParseHeading(line, out var level, out var heading))
            {
                var tag = level == 1 ? "h1" : $"h{level}";
                var cssClass = level == 1 ? " class=\"page-title\"" : string.Empty;
                sb.Append('<').Append(tag).Append(cssClass).Append('>')
                    .Append(RenderInlineMarkdown(heading))
                    .Append("</").Append(tag).Append(">\n");
                i++;
                continue;
            }

            if (IsListLine(rawLine))
            {
                var items = new List<PolicyListItem>();
                while (i < lines.Length && IsListLine(lines[i]))
                {
                    var itemRaw = lines[i];
                    var indent = CountLeadingSpaces(itemRaw);
                    var content = itemRaw.TrimStart();
                    PolicyListItem item;
                    if (content.StartsWith("- ", StringComparison.Ordinal) ||
                        content.StartsWith("* ", StringComparison.Ordinal))
                    {
                        var body = content[2..].TrimStart();
                        var isTask = false;
                        var isChecked = false;
                        if (body.Length >= 4 &&
                            body[0] == '[' &&
                            body[2] == ']' &&
                            char.IsWhiteSpace(body[3]) &&
                            (body[1] == ' ' || body[1] == 'x' || body[1] == 'X'))
                        {
                            isTask = true;
                            isChecked = body[1] is 'x' or 'X';
                            body = body[4..].TrimStart();
                        }

                        item = new PolicyListItem
                        {
                            Marker = null,
                            Task = isTask,
                            Checked = isChecked,
                            Body = body,
                        };
                    }
                    else if (TryParseOrderedMarker(content, out var marker, out var body))
                    {
                        item = new PolicyListItem
                        {
                            Marker = marker,
                            Body = body,
                        };
                    }
                    else
                    {
                        break;
                    }

                    if (indent > 0 && items.Count > 0)
                    {
                        var parent = items.LastOrDefault(x => x.Indent == 0) ?? items[^1];
                        parent.Children.Add(item);
                    }
                    else
                    {
                        items.Add(item);
                    }

                    i++;
                }

                RenderPolicyList(sb, items);
                continue;
            }

            var paragraph = new List<string>();
            while (i < lines.Length)
            {
                var current = lines[i].Trim();
                if (current.Length == 0)
                {
                    break;
                }

                if (paragraph.Count > 0 && IsBlockStart(lines, i))
                {
                    break;
                }

                paragraph.Add(current);
                i++;
            }

            sb.Append("<p>")
                .Append(RenderInlineMarkdown(string.Join(" ", paragraph)))
                .Append("</p>\n");
        }

        return sb.ToString();
    }

    private sealed class PolicyListItem
    {
        public int Indent { get; init; }

        public string? Marker { get; init; }

        public bool Task { get; init; }

        public bool Checked { get; init; }

        public required string Body { get; init; }

        public List<PolicyListItem> Children { get; } = [];
    }

    private static int CountLeadingSpaces(string line)
    {
        var count = 0;
        while (count < line.Length && line[count] == ' ')
        {
            count++;
        }

        return count;
    }

    private static bool TryParseHeading(string line, out int level, out string heading)
    {
        level = 0;
        while (level < line.Length && line[level] == '#')
        {
            level++;
        }

        if (level is < 1 or > 6 || line.Length <= level || line[level] != ' ')
        {
            heading = string.Empty;
            return false;
        }

        heading = line[(level + 1)..].Trim();
        return heading.Length > 0;
    }

    private static bool TryParseOrderedMarker(string line, out string marker, out string body)
    {
        marker = string.Empty;
        body = string.Empty;
        var i = 0;
        while (i < line.Length && char.IsDigit(line[i]))
        {
            i++;
        }

        if (i == 0)
        {
            return false;
        }

        if (i < line.Length && char.IsLetter(line[i]))
        {
            i++;
        }

        if (i >= line.Length || (line[i] != '.' && line[i] != ')') ||
            i + 1 >= line.Length || !char.IsWhiteSpace(line[i + 1]))
        {
            return false;
        }

        marker = line[..(i + 1)];
        body = line[(i + 1)..].TrimStart();
        return true;
    }

    private static bool IsListLine(string rawLine)
    {
        var content = rawLine.TrimStart();
        if (content.StartsWith("- ", StringComparison.Ordinal) ||
            content.StartsWith("* ", StringComparison.Ordinal))
        {
            return true;
        }

        return TryParseOrderedMarker(content, out _, out _);
    }

    private static bool IsBlockStart(string[] lines, int index)
    {
        var rawLine = lines[index];
        var line = rawLine.Trim();
        if (line.Length == 0 ||
            line.StartsWith("```", StringComparison.Ordinal) ||
            line.StartsWith(">", StringComparison.Ordinal) ||
            line is "---" or "***" or "___" ||
            IsListLine(rawLine) ||
            TryParseHeading(line, out _, out _) ||
            IsTableStart(lines, index))
        {
            return true;
        }

        return false;
    }

    private static bool IsTableStart(string[] lines, int index)
    {
        if (!lines[index].TrimStart().StartsWith("|", StringComparison.Ordinal))
        {
            return false;
        }

        return index + 1 < lines.Length && IsTableSeparator(lines[index + 1].Trim());
    }

    private static bool IsTableSeparator(string line)
    {
        if (!line.StartsWith("|", StringComparison.Ordinal))
        {
            return false;
        }

        var cells = SplitTableRow(line);
        if (cells.Count == 0)
        {
            return false;
        }

        foreach (var cell in cells)
        {
            var trimmed = cell.Trim();
            if (trimmed.StartsWith(':'))
            {
                trimmed = trimmed[1..];
            }

            if (trimmed.EndsWith(':'))
            {
                trimmed = trimmed[..^1];
            }

            if (trimmed.Length < 3 || trimmed.Any(ch => ch != '-'))
            {
                return false;
            }
        }

        return true;
    }

    private static List<string> SplitTableRow(string line)
    {
        var trimmed = line.Trim();
        if (trimmed.StartsWith('|'))
        {
            trimmed = trimmed[1..];
        }

        if (trimmed.EndsWith('|'))
        {
            trimmed = trimmed[..^1];
        }

        return trimmed.Split('|').Select(cell => cell.Trim()).ToList();
    }

    private static void RenderPolicyTable(
        StringBuilder sb,
        IReadOnlyList<string> headerCells,
        IReadOnlyList<List<string>> rows)
    {
        sb.Append("<div class=\"table-wrap\"><table class=\"api-table policy-table\">\n<thead><tr>");
        foreach (var cell in headerCells)
        {
            sb.Append("<th>").Append(RenderInlineMarkdown(cell)).Append("</th>");
        }

        sb.Append("</tr></thead>\n<tbody>\n");
        foreach (var row in rows)
        {
            sb.Append("<tr>");
            var columns = Math.Max(headerCells.Count, row.Count);
            for (var column = 0; column < columns; column++)
            {
                var cell = column < row.Count ? row[column] : string.Empty;
                sb.Append("<td>").Append(RenderInlineMarkdown(cell)).Append("</td>");
            }

            sb.Append("</tr>\n");
        }

        sb.Append("</tbody></table></div>\n");
    }

    private static void RenderPolicyList(StringBuilder sb, IReadOnlyList<PolicyListItem> items)
    {
        sb.Append("<ul class=\"policy-list\">\n");
        RenderPolicyListItems(sb, items);
        sb.Append("</ul>\n");
    }

    private static void RenderPolicyListItems(StringBuilder sb, IReadOnlyList<PolicyListItem> items)
    {
        foreach (var item in items)
        {
            var cssClass = "list-item";
            if (item.Marker is not null)
            {
                cssClass += " ordered";
            }

            if (item.Task)
            {
                cssClass += " task";
            }

            sb.Append("<li class=\"").Append(cssClass).Append("\">");
            if (item.Marker is not null)
            {
                sb.Append("<span class=\"list-marker\">")
                    .Append(HtmlEncode(item.Marker))
                    .Append("</span>");
            }

            if (item.Task)
            {
                sb.Append("<input class=\"task-check\" type=\"checkbox\" disabled")
                    .Append(item.Checked ? " checked" : string.Empty)
                    .Append("> ");
            }

            sb.Append("<span class=\"list-text\">")
                .Append(RenderInlineMarkdown(item.Body))
                .Append("</span>");
            if (item.Children.Count > 0)
            {
                sb.Append("\n<ul class=\"policy-sub-list\">\n");
                RenderPolicyListItems(sb, item.Children);
                sb.Append("</ul>\n");
            }

            sb.Append("</li>\n");
        }
    }

    private static string RenderInlineMarkdown(string text)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < text.Length;)
        {
            if (text[i] == '`')
            {
                var end = text.IndexOf('`', i + 1);
                if (end > i)
                {
                    sb.Append("<code>").Append(HtmlEncode(text[(i + 1)..end])).Append("</code>");
                    i = end + 1;
                    continue;
                }
            }

            if (i + 1 < text.Length && text[i] == '*' && text[i + 1] == '*')
            {
                var end = text.IndexOf("**", i + 2, StringComparison.Ordinal);
                if (end > i + 1)
                {
                    sb.Append("<strong>").Append(RenderInlineMarkdown(text[(i + 2)..end])).Append("</strong>");
                    i = end + 2;
                    continue;
                }
            }

            if (text[i] == '[')
            {
                var closeBracket = text.IndexOf(']', i + 1);
                if (closeBracket > i && closeBracket + 1 < text.Length && text[closeBracket + 1] == '(')
                {
                    var closeParen = text.IndexOf(')', closeBracket + 2);
                    if (closeParen > closeBracket + 1)
                    {
                        var label = text[(i + 1)..closeBracket];
                        var url = ResolvePolicyLink(text[(closeBracket + 2)..closeParen]);
                        sb.Append("<a href=\"").Append(HtmlEncode(url)).Append("\">").Append(RenderInlineMarkdown(label)).Append("</a>");
                        i = closeParen + 1;
                        continue;
                    }
                }
            }

            if (text[i] == '<')
            {
                var end = text.IndexOf('>', i + 1);
                if (end > i)
                {
                    var inner = text[(i + 1)..end];
                    if (inner.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                        inner.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                        inner.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
                    {
                        sb.Append("<a href=\"").Append(HtmlEncode(inner)).Append("\">").Append(HtmlEncode(inner)).Append("</a>");
                        i = end + 1;
                        continue;
                    }
                }
            }

            var next = i + 1;
            while (next < text.Length && text[next] is not ('`' or '[' or '<' or '*'))
            {
                next++;
            }

            sb.Append(HtmlEncode(text[i..next]));
            i = next;
        }

        return sb.ToString();
    }

    private static string ResolvePolicyLink(string rawUrl)
    {
        var url = rawUrl.Trim();
        if (url.Equals("PRIVACY.md", StringComparison.OrdinalIgnoreCase))
        {
            return "privacy.html";
        }
        if (url.Equals("PRIVACY.en.md", StringComparison.OrdinalIgnoreCase))
        {
            return "privacy.en.html";
        }
        if (url.Equals("THREAT_MODEL.md", StringComparison.OrdinalIgnoreCase))
        {
            return "threat-model.html";
        }
        if (url.Equals("THREAT_MODEL.en.md", StringComparison.OrdinalIgnoreCase))
        {
            return "threat-model.en.html";
        }
        if (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ||
            url.StartsWith('#'))
        {
            return url;
        }
        return $"{GithubUrl}/blob/main/{url.TrimStart('/')}";
    }

    private static string RenderApiIndex(IReadOnlyList<TypeInfo> types, string version)
    {
        var sb = new StringBuilder();
        sb.Append(RenderHeader("ShotNoTrack.Core API Reference — Shot No Track", "Public API reference for the ShotNoTrack.Core library.", "../"));
        sb.Append("<div class=\"layout\">\n");
        sb.Append(RenderSidebar(types, null));
        sb.Append("<main id=\"main\" class=\"content\">\n");
        sb.Append("<nav class=\"breadcrumb\" aria-label=\"Breadcrumb\"><a href=\"../index.html?lang=en\">Home</a><span>/</span><span>Core API</span></nav>\n");
        sb.Append("<h1 class=\"page-title\">ShotNoTrack.Core API</h1>\n");
        sb.Append($"<p class=\"lead\">Public API reference for <code>ShotNoTrack.Core</code> {HtmlEncode(version)} (<code>net10.0</code>, <code>LGPL-3.0-or-later</code>).</p>\n");
        sb.Append("<div class=\"notice\"><strong>Experimental preview.</strong> The public API and vault format may change before <code>1.0.0</code>. This library has not undergone an independent security audit; do not use it as the sole archive for sensitive material.</div>\n");
        sb.Append("<section id=\"quickstart\"><h2>Quick start</h2>");
        sb.Append("<p>Install the preview package from NuGet, then create an encrypted vault with an external recovery code and Base passwords:</p>");
        sb.Append("<pre class=\"code-block\"><code>dotnet add package ShotNoTrack.Core --prerelease</code></pre>");
        sb.Append("<pre class=\"code-block\"><code>using ShotNoTrack.Core;\n\nvar vaultPath = Path.Combine(Path.GetTempPath(), \"shotnotrack-demo.snt\");\nusing var vault = Vault.Create(\n    vaultPath,\n    activatedPassword: \"replace-with-a-strong-password\",\n    activatedBaseIndex: 0);\nvar recoveryCode = vault.TakeRecoveryCode(); // show once; store offline\nusing var session = vault.UnlockBase(0, \"replace-with-a-strong-password\");\nsession.SaveSlot(0, Encoding.UTF8.GetBytes(\"hello\"), SlotMediaType.Text);</code></pre>");
        sb.Append("<p>See the <a href=\"" + GithubUrl + "/blob/main/ShotNoTrack.Core/README.md\">Core README</a>, <a href=\"" + GithubUrl + "/blob/main/SNTEX.md\">SNTEX.md</a> and the <a href=\"../threat-model.en.html\">threat model</a> for security boundaries and limitations.</p>");
        sb.Append("</section>\n");
        sb.Append("<section id=\"types\"><h2>Public types</h2>");
        sb.Append("<div class=\"table-wrap\"><table class=\"api-table\"><thead><tr><th>Type</th><th>Kind</th><th>Summary</th></tr></thead><tbody>");
        foreach (var type in types)
        {
            var summary = string.IsNullOrWhiteSpace(type.SummaryHtml) || type.SummaryHtml.Contains("No XML documentation comment", StringComparison.Ordinal)
                ? "<span class=\"muted\">—</span>"
                : type.SummaryHtml;
            sb.Append("<tr>");
            sb.Append($"<td><a href=\"{HtmlEncode(type.Slug)}.html\"><code>{HtmlEncode(type.Name)}</code></a></td>");
            sb.Append($"<td><span class=\"kind-badge\">{HtmlEncode(type.KindLabel)}</span></td>");
            sb.Append($"<td><div class=\"doc doc-compact\">{summary}</div></td>");
            sb.Append("</tr>");
        }
        sb.Append("</tbody></table></div></section>\n");
        sb.Append("</main>\n</div>\n");
        sb.Append(RenderFooter());
        sb.Append("</body>\n</html>\n");
        return sb.ToString();
    }

    private static string RenderTypePage(TypeInfo type, IReadOnlyList<TypeInfo> types)
    {
        var sb = new StringBuilder();
        var description = $"ShotNoTrack.Core.{type.Name} — {type.KindLabel} API reference.";
        sb.Append(RenderHeader($"{type.Name} — ShotNoTrack.Core API", description, "../"));
        sb.Append("<div class=\"layout\">\n");
        sb.Append(RenderSidebar(types, type.Slug));
        sb.Append("<main id=\"main\" class=\"content\">\n");
        sb.Append("<nav class=\"breadcrumb\" aria-label=\"Breadcrumb\"><a href=\"../index.html?lang=en\">Home</a><span>/</span><a href=\"index.html\">Core API</a><span>/</span><span>" + HtmlEncode(type.Name) + "</span></nav>\n");
        sb.Append("<div class=\"type-header\">");
        sb.Append($"<div class=\"type-kicker\"><span class=\"kind-badge\">{HtmlEncode(type.KindLabel)}</span><span><code>ShotNoTrack.Core</code></span></div>");
        sb.Append($"<h1 class=\"page-title\"><code>{HtmlEncode(type.Name)}</code></h1>");
        sb.Append($"<pre class=\"type-signature\"><code>{HtmlEncode(type.Declaration)}</code></pre>");
        sb.Append("</div>\n");
        sb.Append($"<div class=\"doc type-summary\">{type.SummaryHtml}</div>\n");
        if (!string.IsNullOrWhiteSpace(type.RemarksHtml))
        {
            sb.Append("<div class=\"doc type-remarks\"><h2>Remarks</h2>").Append(type.RemarksHtml).Append("</div>\n");
        }

        if (type.Type.IsEnum)
        {
            sb.Append(RenderMemberTable(type, "Value", "Values", "values"));
        }
        else
        {
            sb.Append(RenderMemberCards(type, "Constructor", "Constructors", "constructors"));
            sb.Append(RenderMemberTable(type, "Field", "Fields", "fields"));
            sb.Append(RenderMemberCards(type, "Property", "Properties", "properties"));
            sb.Append(RenderMemberCards(type, "Method", "Methods", "methods"));
            sb.Append(RenderMemberCards(type, "Event", "Events", "events"));
            if (type.Members.Count == 0)
            {
                sb.Append("<p class=\"muted\">This type exposes no declared public members beyond its declaration.</p>");
            }
        }

        sb.Append("</main>\n</div>\n");
        sb.Append(RenderFooter());
        sb.Append("</body>\n</html>\n");
        return sb.ToString();
    }

    private sealed class TypeInfo
    {
        public required Type Type { get; init; }
        public string Name => Type.Name;
        public required string Slug { get; init; }
        public required string KindLabel { get; init; }
        public required string Declaration { get; init; }
        public ConstructorInfo? PrimaryConstructor { get; init; }
        public XElement? Doc { get; init; }
        public List<MemberDoc> Members { get; } = [];
        public string SummaryHtml { get; set; } = string.Empty;
        public string RemarksHtml { get; set; } = string.Empty;
    }

    private sealed class MemberDoc
    {
        public required MemberInfo Member { get; init; }
        public required string Kind { get; init; }
        public required string Name { get; init; }
        public required string Anchor { get; init; }
        public required string Signature { get; init; }
        public string? XmlId { get; init; }
        public XElement? Doc { get; init; }
        public string SummaryHtml { get; set; } = string.Empty;
        public string ReturnsHtml { get; set; } = string.Empty;
        public string RemarksHtml { get; set; } = string.Empty;
        public string ValueHtml { get; set; } = string.Empty;
        public string ExampleHtml { get; set; } = string.Empty;
        public Dictionary<string, string> ParamDocs { get; set; } = new(StringComparer.Ordinal);
        public List<(string Cref, string Html)> ExceptionDocs { get; set; } = [];
    }

    private const string SiteCss = """
:root {
  color-scheme: dark;
  --bg: #0a1014;
  --bg-soft: #0f171d;
  --panel: #121c23;
  --panel-2: #17242d;
  --border: #24343f;
  --border-soft: #1b2a33;
  --text: #e8eef2;
  --muted: #9cb0bd;
  --faint: #718692;
  --accent: #5ad7c8;
  --accent-strong: #8df3e5;
  --accent-soft: rgba(90, 215, 200, 0.12);
  --danger: #ffbe85;
  --code-bg: #0b1319;
  --radius: 12px;
  --sans: "Segoe UI", "Inter", system-ui, -apple-system, BlinkMacSystemFont, sans-serif;
  --mono: ui-monospace, "Cascadia Mono", "SFMono-Regular", Consolas, "Liberation Mono", monospace;
}
* { box-sizing: border-box; }
html { scroll-behavior: smooth; }
body {
  margin: 0;
  background: radial-gradient(1100px 560px at 78% -10%, rgba(90, 215, 200, 0.10), transparent 65%), var(--bg);
  color: var(--text);
  font: 15px/1.65 var(--sans);
  -webkit-font-smoothing: antialiased;
}
a { color: var(--accent); text-decoration: none; }
a:hover { color: var(--accent-strong); text-decoration: underline; text-underline-offset: 3px; }
code, pre { font-family: var(--mono); }
code { font-size: 0.9em; }
p code, li code, td code, h1 code, h2 code, h3 code {
  background: var(--code-bg);
  border: 1px solid var(--border-soft);
  border-radius: 5px;
  padding: 0.12em 0.36em;
  color: #d7f3ee;
}
pre { margin: 0; overflow-x: auto; }
pre code { border: 0; padding: 0; background: transparent; }
.skip-link {
  position: absolute; left: -999px; top: 8px; z-index: 100;
  background: var(--accent); color: #06201c; padding: 8px 12px; border-radius: 6px; font-weight: 700;
}
.skip-link:focus { left: 12px; }
.site-header {
  position: sticky; top: 0; z-index: 20;
  background: rgba(10, 16, 20, 0.88);
  border-bottom: 1px solid var(--border-soft);
  backdrop-filter: blur(14px);
}
.header-inner {
  max-width: 1280px; margin: 0 auto; padding: 0.7rem 1.4rem;
  display: flex; align-items: center; justify-content: space-between; gap: 1rem;
}
.brand { display: inline-flex; align-items: center; gap: 0.6rem; color: var(--text); font-weight: 700; letter-spacing: 0.01em; }
.brand:hover { text-decoration: none; color: var(--accent-strong); }
.brand img { border-radius: 7px; }
.top-nav { display: flex; flex-wrap: wrap; gap: 1.2rem; align-items: center; font-size: 0.94rem; }
.top-nav a { color: var(--muted); }
.top-nav a:hover { color: var(--accent-strong); text-decoration: none; }
.landing { max-width: 1120px; margin: 0 auto; padding: 4.2rem 1.4rem 4rem; }
.hero { padding: 1.2rem 0 2.8rem; max-width: 850px; }
.eyebrow { color: var(--accent); text-transform: uppercase; letter-spacing: 0.16em; font-size: 0.76rem; font-weight: 700; }
.hero h1 { margin: 0.55rem 0 0.7rem; font-size: clamp(2.2rem, 5vw, 3.5rem); line-height: 1.1; letter-spacing: -0.035em; }
.hero h1 span { color: var(--accent); font-weight: 500; }
.lead { color: var(--muted); font-size: 1.08rem; max-width: 760px; }
.hero-actions { display: flex; flex-wrap: wrap; gap: 0.75rem; margin: 1.6rem 0 1.3rem; }
.button {
  display: inline-flex; align-items: center; justify-content: center;
  border: 1px solid var(--border); border-radius: 8px; padding: 0.62rem 1.05rem;
  color: var(--text); font-weight: 600; background: var(--panel);
}
.button:hover { border-color: var(--accent); color: var(--accent-strong); text-decoration: none; }
.button.primary { background: var(--accent); border-color: var(--accent); color: #06201c; }
.button.primary:hover { background: var(--accent-strong); color: #06201c; }
.chip-row { display: flex; flex-wrap: wrap; gap: 0.55rem; }
.chip {
  display: inline-flex; gap: 0.35rem; align-items: center;
  border: 1px solid var(--border-soft); background: rgba(18, 28, 35, 0.7);
  border-radius: 999px; padding: 0.3rem 0.72rem; color: var(--muted); font-size: 0.84rem;
}
.landing-grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(280px, 1fr)); gap: 1rem; }
.panel, .card {
  background: linear-gradient(180deg, var(--panel), var(--bg-soft));
  border: 1px solid var(--border-soft); border-radius: var(--radius); padding: 1.3rem 1.4rem;
}
.panel h2 { margin: 0 0 0.5rem; font-size: 1.08rem; }
.panel p:last-child { margin-bottom: 0; }
.muted, .doc .muted { color: var(--faint); }
.text-link { font-weight: 600; }
.layout {
  max-width: 1280px; margin: 0 auto; padding: 1.7rem 1.4rem 4rem;
  display: grid; grid-template-columns: 252px minmax(0, 1fr); gap: 2.1rem;
}
.sidebar { position: sticky; top: 76px; align-self: start; max-height: calc(100vh - 98px); overflow-y: auto; padding-right: 0.35rem; }
.sidebar-home, .sidebar-title { display: block; }
.sidebar-home { color: var(--muted); font-size: 0.86rem; margin-bottom: 0.55rem; }
.sidebar-title { color: var(--text); font-weight: 700; font-size: 1.02rem; margin-bottom: 0.35rem; }
.sidebar-title:hover { text-decoration: none; color: var(--accent-strong); }
.sidebar-label { color: var(--faint); text-transform: uppercase; letter-spacing: 0.12em; font-size: 0.69rem; font-weight: 700; margin: 1rem 0 0.45rem; }
.type-nav { list-style: none; margin: 0; padding: 0; border-top: 1px solid var(--border-soft); }
.type-nav li { border-bottom: 1px solid var(--border-soft); }
.type-nav a { display: flex; align-items: baseline; justify-content: space-between; gap: 0.5rem; padding: 0.42rem 0.45rem; color: var(--muted); font-size: 0.88rem; border-radius: 5px; }
.type-nav a:hover { color: var(--text); background: rgba(255, 255, 255, 0.035); text-decoration: none; }
.type-nav a.active { color: var(--accent-strong); background: var(--accent-soft); font-weight: 600; }
.kind-mini { color: var(--faint); font-size: 0.68rem; white-space: nowrap; }
.type-nav a.active .kind-mini { color: var(--accent); }
.content { min-width: 0; }
.breadcrumb { display: flex; flex-wrap: wrap; gap: 0.55rem; align-items: center; color: var(--faint); font-size: 0.86rem; margin-bottom: 0.65rem; }
.breadcrumb span { color: var(--faint); }
.page-title { margin: 0 0 0.7rem; font-size: clamp(1.85rem, 3.5vw, 2.55rem); line-height: 1.15; letter-spacing: -0.025em; }
.page-title code { background: transparent; border: 0; padding: 0; color: var(--text); font-family: var(--sans); font-size: inherit; }
h2 { margin-top: 2rem; margin-bottom: 0.7rem; font-size: 1.3rem; letter-spacing: -0.01em; }
h3 { margin: 0 0 0.4rem; font-size: 0.86rem; color: var(--muted); text-transform: uppercase; letter-spacing: 0.08em; }
section { scroll-margin-top: 84px; }
.notice {
  margin: 1.1rem 0 1.4rem; padding: 0.8rem 1rem; border-radius: 9px;
  background: rgba(255, 190, 133, 0.07); border: 1px solid rgba(255, 190, 133, 0.28);
  color: #f1d8c0; font-size: 0.92rem;
}
.code-block {
  background: var(--code-bg); border: 1px solid var(--border-soft); border-radius: 9px;
  padding: 0.95rem 1rem; margin: 0.8rem 0 1rem; font-size: 0.87rem; line-height: 1.55;
}
.type-header { margin-bottom: 1rem; }
.type-kicker { display: flex; flex-wrap: wrap; gap: 0.65rem; align-items: center; color: var(--muted); font-size: 0.86rem; margin-bottom: 0.45rem; }
.kind-badge {
  display: inline-flex; align-items: center; white-space: nowrap;
  padding: 0.14rem 0.55rem; border-radius: 999px; border: 1px solid rgba(90, 215, 200, 0.34);
  background: var(--accent-soft); color: var(--accent-strong); font-size: 0.76rem; font-weight: 600;
}
.type-signature, .member-signature {
  background: var(--code-bg); border: 1px solid var(--border-soft); border-radius: 9px;
  padding: 0.85rem 0.95rem; font-size: 0.86rem; line-height: 1.55; color: #d9f6f0;
}
.type-signature { margin: 0.7rem 0 1rem; }
.doc p { margin: 0.55rem 0; }
.doc p:first-child { margin-top: 0; }
.doc p:last-child { margin-bottom: 0; }
.doc-compact p { margin: 0; }
.doc ul, .doc ol { margin: 0.5rem 0; padding-left: 1.4rem; }
.doc-code { background: var(--code-bg); border: 1px solid var(--border-soft); border-radius: 8px; padding: 0.8rem 0.9rem; margin: 0.65rem 0; font-size: 0.85rem; }
.doc-example { border-left: 2px solid var(--border); padding-left: 0.9rem; margin: 0.6rem 0; }
.type-summary { font-size: 1rem; color: #cbd9e1; margin-bottom: 1.2rem; }
.type-remarks { margin-top: 1.3rem; }
.member-section { margin-top: 2.1rem; }
.member-section > h2 { padding-bottom: 0.4rem; border-bottom: 1px solid var(--border-soft); }
.member {
  background: linear-gradient(180deg, rgba(23, 36, 45, 0.72), rgba(18, 28, 35, 0.55));
  border: 1px solid var(--border-soft); border-radius: var(--radius);
  padding: 1rem 1.1rem 1.05rem; margin: 0.85rem 0; scroll-margin-top: 88px;
}
.member-head { display: flex; align-items: center; gap: 0.55rem; margin-bottom: 0.55rem; }
.member-kind { color: var(--accent); border: 1px solid rgba(90, 215, 200, 0.25); border-radius: 5px; padding: 0.06rem 0.42rem; font-size: 0.68rem; text-transform: uppercase; letter-spacing: 0.08em; font-weight: 700; }
.member-name { color: var(--muted); font-size: 0.84rem; font-family: var(--mono); }
.member-signature { margin: 0 0 0.7rem; }
.member-block { margin-top: 0.8rem; }
.params-table, .member-table, .api-table { width: 100%; border-collapse: collapse; font-size: 0.9rem; }
.table-wrap { overflow-x: auto; border: 1px solid var(--border-soft); border-radius: 9px; background: rgba(11, 19, 25, 0.45); }
.params-table th, .params-table td, .member-table th, .member-table td, .api-table th, .api-table td {
  text-align: left; vertical-align: top; padding: 0.6rem 0.72rem; border-bottom: 1px solid var(--border-soft);
}
.params-table tr:last-child td, .member-table tr:last-child td, .api-table tr:last-child td { border-bottom: 0; }
.params-table th, .member-table th, .api-table th {
  color: var(--muted); font-size: 0.76rem; text-transform: uppercase; letter-spacing: 0.08em;
  background: rgba(255, 255, 255, 0.025); font-weight: 700;
}
.member-table tr, .api-table tr { scroll-margin-top: 88px; }
.member-table tr:target, .member:target { border-color: rgba(90, 215, 200, 0.55); }
.table-signature { margin: 0; font-size: 0.81rem; white-space: pre-wrap; overflow-wrap: anywhere; background: transparent; border: 0; padding: 0; }
.member-anchor { color: var(--accent-strong); }
.exception-list { margin: 0.35rem 0 0; padding-left: 1.25rem; }
.exception-list li { margin: 0.25rem 0; }
.site-footer { border-top: 1px solid var(--border-soft); color: var(--faint); font-size: 0.82rem; }
.footer-inner { max-width: 1280px; margin: 0 auto; padding: 1rem 1.4rem 1.3rem; display: flex; flex-wrap: wrap; justify-content: space-between; gap: 0.6rem 1rem; }
@media (max-width: 920px) {
  .layout { display: block; padding-top: 1.1rem; }
  .sidebar { position: static; max-height: none; margin-bottom: 1.5rem; padding: 0.8rem; border: 1px solid var(--border-soft); border-radius: var(--radius); background: rgba(18, 28, 35, 0.55); }
  .sidebar-home { display: none; }
  .type-nav { columns: 2; column-gap: 1rem; border-top: 0; }
  .type-nav li { break-inside: avoid; }
  .landing { padding-top: 2.3rem; }
}
@media (max-width: 560px) {
  .header-inner { padding: 0.65rem 1rem; }
  .top-nav { gap: 0.7rem; font-size: 0.84rem; }
  .layout, .landing { padding-left: 1rem; padding-right: 1rem; }
  .type-nav { columns: 1; }
  .member { padding: 0.85rem; }
}
@media print {
  .site-header, .sidebar, .site-footer { display: none; }
  body { background: #fff; color: #111; }
  .layout { display: block; max-width: none; }
  pre, code { white-space: pre-wrap; overflow-wrap: anywhere; }
}
""";
}
