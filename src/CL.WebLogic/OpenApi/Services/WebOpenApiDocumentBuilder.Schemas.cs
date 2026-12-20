using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.Json.Serialization.Metadata;
using CL.WebLogic.Auth.Handlers;
using CL.WebLogic.Configuration.Models;
using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Routing.Models;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Security.Identity;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing.Patterns;

namespace CL.WebLogic.OpenApi.Services;

public sealed partial class WebOpenApiDocumentBuilder
{
    /// <summary>Component schemas of one document: object types are named once and referenced.</summary>
    private sealed class SchemaSet(WebOpenApiDocumentBuilder owner)
    {
        private readonly Dictionary<Type, string> _names = [];

        public JsonObject Components { get; } = [];

        public JsonNode Inline(Type type, JsonSerializerOptions options) =>
            JsonSchemaExporter.GetJsonSchemaAsNode(owner.SchemaOptions(options), type, ExporterOptions);

        public JsonNode Reference(Type type, JsonSerializerOptions options)
        {
            if (_names.TryGetValue(type, out var known))
                return Ref(known);
            var schema = Inline(type, options);
            if (!IsObject(schema) || IsDictionary(type))
                return schema;

            var name = UniqueName(type);
            _names[type] = name;
            Components[name] = RebaseReferences(schema, "#/components/schemas/" + name);
            return Ref(name);
        }

        private static JsonObject Ref(string name) => new() { ["$ref"] = "#/components/schemas/" + name };

        private static bool IsObject(JsonNode schema) => schema is JsonObject obj && obj["type"] switch
        {
            JsonValue v => v.TryGetValue<string>(out var s) && s == "object",
            JsonArray a => a.Any(n => n is JsonValue v && v.TryGetValue<string>(out var s) && s == "object"),
            _ => false
        };

        private static bool IsDictionary(Type type) =>
            type.GetInterfaces().Append(type).Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IDictionary<,>) || i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>));

        // The exporter writes references to recursive types relative to the schema root ("#", "#/properties/x").
        private static JsonNode RebaseReferences(JsonNode node, string root)
        {
            switch (node)
            {
                case JsonObject obj:
                    foreach (var (key, value) in obj.ToList())
                    {
                        if (key == "$ref" && value is JsonValue v && v.TryGetValue<string>(out var target) && target.StartsWith('#'))
                            obj[key] = root + target[1..];
                        else if (value is not null)
                            RebaseReferences(value, root);
                    }
                    break;
                case JsonArray array:
                    foreach (var item in array)
                        if (item is not null)
                            RebaseReferences(item, root);
                    break;
            }
            return node;
        }

        private string UniqueName(Type type)
        {
            var name = Name(type);
            var unique = name;
            for (var n = 2; Components.ContainsKey(unique); n++)
                unique = name + n.ToString(CultureInfo.InvariantCulture);
            return unique;
        }

        private static string Name(Type type)
        {
            if (Nullable.GetUnderlyingType(type) is { } inner)
                return Name(inner);
            if (!type.IsGenericType)
                return type.Name;
            var tick = type.Name.IndexOf('`', StringComparison.Ordinal);
            return (tick > 0 ? type.Name[..tick] : type.Name) + "Of" + string.Join("And", type.GetGenericArguments().Select(Name));
        }
    }
}
