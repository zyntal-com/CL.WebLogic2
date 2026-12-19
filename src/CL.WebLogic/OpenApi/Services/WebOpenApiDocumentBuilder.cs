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

/// <summary>
/// Builds OpenAPI 3.1 documents of the site's API routes (<see cref="WebRouteKind.Api"/>, except WebLogic's own
/// <c>/_weblogic</c> endpoints and routes marked <c>ExcludeFromOpenApi</c>), one per API version and one with every version. Schemas come from <see cref="JsonSchemaExporter"/> with each route's JSON options, so
/// they match what the route reads and writes. Documents are cached until the routes or the configuration change.
/// </summary>
public sealed class WebOpenApiDocumentBuilder
{
    private static readonly JsonSchemaExporterOptions ExporterOptions = new() { TreatNullObliviousAsNonNullable = true };
    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = false };

    private readonly WebRouteRegistry _routes;
    private readonly WebLogicConfigHolder _config;
    private readonly IEnumerable<IWebAuthenticationHandler> _handlers;
    private readonly ConditionalWeakTable<JsonSerializerOptions, JsonSerializerOptions> _schemaOptions = new();
    private volatile Cache? _cache;

    /// <summary>Creates the builder.</summary>
    public WebOpenApiDocumentBuilder(WebRouteRegistry routes, WebLogicConfigHolder config, IEnumerable<IWebAuthenticationHandler> handlers)
    {
        _routes = routes ?? throw new ArgumentNullException(nameof(routes));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _handlers = handlers ?? throw new ArgumentNullException(nameof(handlers));
    }

    /// <summary>The API versions routes declare (<c>MapApiVersion</c>), sorted.</summary>
    public IReadOnlyList<string> Versions =>
        [.. _routes.Routes.Select(r => r.Metadata).Where(Listed).Select(m => m.Api.Version).OfType<string>()
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>
    /// The document as UTF-8 JSON: every listed API route when <paramref name="version"/> is null, otherwise the
    /// routes of that version. Null when the version is unknown.
    /// </summary>
    public byte[]? Build(string? version = null)
    {
        var config = _config.Current;
        var cache = _cache;
        if (cache is null || cache.RouteVersion != _routes.Version || !ReferenceEquals(cache.Config, config))
        {
            cache = new Cache(_routes.Version, config);
            _cache = cache;
        }
        return cache.Documents.GetOrAdd(version ?? string.Empty, key => BuildDocument(config, key.Length == 0 ? null : key)) is { Length: > 0 } bytes ? bytes : null;
    }

    private byte[] BuildDocument(WebLogicConfig config, string? version)
    {
        var routes = _routes.Routes.Select(r => r)
            .Where(r => Listed(r.Metadata) && (version is null || string.Equals(r.Metadata.Api.Version, version, StringComparison.Ordinal)))
            .OrderBy(r => r.Metadata.Pattern, StringComparer.Ordinal)
            .ToList();
        if (version is not null && routes.Count == 0)
            return [];

        var schemas = new SchemaSet(this);
        var paths = new JsonObject();
        var operationIds = new HashSet<string>(StringComparer.Ordinal);
        var schemes = SecuritySchemes(config);
        foreach (var route in routes)
        {
            var (path, pathParameters) = ParsePath(route.Metadata.Pattern);
            if (paths[path] is not JsonObject item)
                paths[path] = item = new JsonObject();
            foreach (var method in route.Metadata.Methods)
            {
                var name = method.ToLowerInvariant();
                if (name is "head" or "options" || item.ContainsKey(name))
                    continue;
                item[name] = Operation(route, method, pathParameters, schemas, schemes, operationIds);
            }
        }

        var info = new JsonObject
        {
            ["title"] = string.IsNullOrWhiteSpace(config.SiteName) ? "API" : config.SiteName + " API",
            ["version"] = version ?? "all"
        };
        var document = new JsonObject
        {
            ["openapi"] = "3.1.1",
            ["info"] = info,
            ["jsonSchemaDialect"] = "https://spec.openapis.org/oas/3.1/dialect/base"
        };
        if (Uri.TryCreate(config.PublicBaseUrl, UriKind.Absolute, out var server))
            document["servers"] = new JsonArray(new JsonObject { ["url"] = server.GetLeftPart(UriPartial.Path).TrimEnd('/') });
        document["paths"] = paths;
        var components = new JsonObject();
        if (schemas.Components.Count > 0)
            components["schemas"] = schemas.Components;
        if (schemes.Count > 0)
            components["securitySchemes"] = new JsonObject(schemes.Select(s => KeyValuePair.Create(s.Key, (JsonNode?)s.Value.DeepClone())));
        if (components.Count > 0)
            document["components"] = components;
        var tags = routes.SelectMany(r => r.Metadata.Tags).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        if (tags.Count > 0)
            document["tags"] = new JsonArray([.. tags.Select(t => (JsonNode)new JsonObject { ["name"] = t })]);
        return JsonSerializer.SerializeToUtf8Bytes(document, WriteOptions);
    }

    // WebLogic's own endpoints (/_weblogic/...) are described in the guides, not in the site's API document.
    private static bool Listed(WebRouteMetadata metadata) =>
        metadata.Kind == WebRouteKind.Api && !metadata.Api.Hidden && !metadata.Pattern.StartsWith("/_weblogic", StringComparison.OrdinalIgnoreCase);

    private static JsonObject Operation(WebRouteDefinition route, string method, IReadOnlyList<JsonObject> pathParameters,
        SchemaSet schemas, IReadOnlyDictionary<string, JsonObject> schemes, HashSet<string> operationIds)
    {
        var metadata = route.Metadata;
        var api = metadata.Api;
        var operation = new JsonObject();
        if (metadata.Tags.Count > 0)
            operation["tags"] = new JsonArray([.. metadata.Tags.Select(t => (JsonNode)JsonValue.Create(t))]);
        if (metadata.Description.Length > 0)
            operation["summary"] = metadata.Description;
        var description = AccessDescription(metadata);
        if (description.Length > 0)
            operation["description"] = description;
        operation["operationId"] = UniqueOperationId(metadata, method, operationIds);

        var parameters = new JsonArray();
        foreach (var parameter in pathParameters)
            parameters.Add(parameter.DeepClone());
        foreach (var parameter in api.Parameters)
        {
            var node = new JsonObject
            {
                ["name"] = parameter.Name,
                ["in"] = parameter.In,
                ["required"] = parameter.Required,
                ["schema"] = schemas.Inline(parameter.Type, route.JsonOptions)
            };
            if (parameter.Description is not null)
                node["description"] = parameter.Description;
            parameters.Add(node);
        }
        if (parameters.Count > 0)
            operation["parameters"] = parameters;

        if (api.RequestType is { } requestType && !HttpMethods.IsGet(method) && !HttpMethods.IsDelete(method))
        {
            operation["requestBody"] = new JsonObject
            {
                ["required"] = true,
                ["content"] = new JsonObject { [api.RequestContentType] = new JsonObject { ["schema"] = schemas.Reference(requestType, route.JsonOptions) } }
            };
        }

        var responses = new JsonObject();
        var documented = api.Responses.ToList();
        if (!documented.Any(r => r.StatusCode is >= 200 and < 300))
            documented.Insert(0, new WebApiResponse(StatusCodes.Status200OK, null));
        if (!metadata.AllowAnonymous)
        {
            AddProblem(documented, StatusCodes.Status401Unauthorized);
            AddProblem(documented, StatusCodes.Status403Forbidden);
        }
        if (api.RequestType is not null)
            AddProblem(documented, StatusCodes.Status400BadRequest);
        foreach (var response in documented.OrderBy(r => r.StatusCode))
        {
            var node = new JsonObject { ["description"] = response.Description ?? ReasonPhrase(response.StatusCode) };
            if (response.Type is { } type)
                node["content"] = new JsonObject { [response.ContentType] = new JsonObject { ["schema"] = schemas.Reference(type, route.JsonOptions) } };
            if (api.IsDeprecated && response.StatusCode is >= 200 and < 300)
                node["headers"] = DeprecationHeaders(api);
            responses[response.StatusCode.ToString(CultureInfo.InvariantCulture)] = node;
        }
        operation["responses"] = responses;

        if (api.IsDeprecated)
            operation["deprecated"] = true;
        // Anonymous routes accept a caller with or without credentials ({} = no requirement).
        var security = new JsonArray();
        if (metadata.AllowAnonymous)
            security.Add(new JsonObject());
        foreach (var scheme in schemes.Keys)
            security.Add(new JsonObject { [scheme] = new JsonArray() });
        if (security.Count > 0)
            operation["security"] = security;
        return operation;
    }

    private static void AddProblem(List<WebApiResponse> responses, int status)
    {
        if (responses.All(r => r.StatusCode != status))
            responses.Add(new WebApiResponse(status, status == StatusCodes.Status400BadRequest ? typeof(HttpValidationProblemDetails) : typeof(Microsoft.AspNetCore.Mvc.ProblemDetails), WebApiRouteExtensions.ProblemContentType));
    }

    private static JsonObject DeprecationHeaders(WebApiDescription api)
    {
        var headers = new JsonObject
        {
            ["Deprecation"] = new JsonObject { ["description"] = "When this operation was deprecated (RFC 9745).", ["schema"] = new JsonObject { ["type"] = "string" } }
        };
        if (api.Sunset is not null)
            headers["Sunset"] = new JsonObject { ["description"] = "When this operation stops working (RFC 8594).", ["schema"] = new JsonObject { ["type"] = "string" } };
        return headers;
    }

    private static string AccessDescription(WebRouteMetadata metadata)
    {
        var parts = new List<string>();
        if (metadata.RequiredGroups.Count > 0)
            parts.Add("Groups (any): " + string.Join(", ", metadata.RequiredGroups) + ".");
        if (metadata.RequiredPermissions.Count > 0)
            parts.Add("Permissions (all): " + string.Join(", ", metadata.RequiredPermissions) + ".");
        foreach (var any in metadata.RequiredAnyPermissions)
            parts.Add("Permissions (any): " + string.Join(", ", any) + ".");
        if (metadata.Policies.Count > 0)
            parts.Add("Policies: " + string.Join(", ", metadata.Policies) + ".");
        if (metadata.Api.DeprecationLink is { } link)
            parts.Add("Deprecated: see " + link + ".");
        return string.Join(" ", parts);
    }

    private static string UniqueOperationId(WebRouteMetadata metadata, string method, HashSet<string> used)
    {
        var baseId = metadata.Name.Length > 0 && metadata.Methods.Count == 1
            ? metadata.Name
            : method.ToLowerInvariant() + "_" + metadata.Pattern;
        var builder = new StringBuilder();
        foreach (var c in baseId)
            builder.Append(char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' ? c : '_');
        var id = builder.ToString().Trim('_');
        var unique = id;
        for (var n = 2; !used.Add(unique); n++)
            unique = id + "_" + n.ToString(CultureInfo.InvariantCulture);
        return unique;
    }

    private Dictionary<string, JsonObject> SecuritySchemes(WebLogicConfig config)
    {
        var schemes = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        var handlers = _handlers.Select(h => h.Scheme).ToHashSet(StringComparer.Ordinal);
        if (config.Auth.ApiKeys.Enabled && handlers.Contains(WebAuthenticationSchemes.ApiKey))
            schemes["apiKey"] = new JsonObject { ["type"] = "apiKey", ["in"] = "header", ["name"] = config.Auth.ApiKeys.HeaderName };
        if (handlers.Contains(WebAuthenticationSchemes.Bearer))
            schemes["bearer"] = new JsonObject { ["type"] = "http", ["scheme"] = "bearer" };
        if (handlers.Contains(WebAuthenticationSchemes.Session))
            schemes["session"] = new JsonObject
            {
                ["type"] = "apiKey",
                ["in"] = "cookie",
                ["name"] = config.Security.Session.CookieName,
                ["description"] = "The browser session. Unsafe methods also need the CSRF token (GET /_weblogic/csrf, sent as X-CSRF-Token)."
            };
        return schemes;
    }

    private static (string Path, IReadOnlyList<JsonObject> Parameters) ParsePath(string pattern)
    {
        var parsed = RoutePatternFactory.Parse(pattern);
        var path = new StringBuilder();
        var parameters = new List<JsonObject>();
        foreach (var segment in parsed.PathSegments)
        {
            path.Append('/');
            foreach (var part in segment.Parts)
            {
                switch (part)
                {
                    case RoutePatternLiteralPart literal:
                        path.Append(literal.Content);
                        break;
                    case RoutePatternSeparatorPart separator:
                        path.Append(separator.Content);
                        break;
                    case RoutePatternParameterPart parameter:
                        path.Append('{').Append(parameter.Name).Append('}');
                        var node = new JsonObject
                        {
                            ["name"] = parameter.Name,
                            ["in"] = "path",
                            ["required"] = true,
                            ["schema"] = ConstraintSchema(parameter)
                        };
                        if (parameter.IsCatchAll)
                            node["description"] = "The rest of the path; may contain '/'.";
                        parameters.Add(node);
                        break;
                }
            }
        }
        return (path.Length == 0 ? "/" : path.ToString(), parameters);
    }

    private static JsonObject ConstraintSchema(RoutePatternParameterPart parameter)
    {
        foreach (var policy in parameter.ParameterPolicies)
        {
            switch (policy.Content)
            {
                case "int":
                    return new JsonObject { ["type"] = "integer", ["format"] = "int32" };
                case "long":
                    return new JsonObject { ["type"] = "integer", ["format"] = "int64" };
                case "bool":
                    return new JsonObject { ["type"] = "boolean" };
                case "decimal" or "double" or "float":
                    return new JsonObject { ["type"] = "number" };
                case "guid":
                    return new JsonObject { ["type"] = "string", ["format"] = "uuid" };
                case "datetime":
                    return new JsonObject { ["type"] = "string", ["format"] = "date-time" };
            }
        }
        return new JsonObject { ["type"] = "string" };
    }

    private static string ReasonPhrase(int status) =>
        Microsoft.AspNetCore.WebUtilities.ReasonPhrases.GetReasonPhrase(status) is { Length: > 0 } phrase ? phrase : "Response";

    private JsonSerializerOptions SchemaOptions(JsonSerializerOptions options) =>
        _schemaOptions.GetValue(options, static o =>
        {
            var copy = new JsonSerializerOptions(o);
            copy.TypeInfoResolver ??= new DefaultJsonTypeInfoResolver();
            copy.MakeReadOnly();
            return copy;
        });

    private sealed record Cache(long RouteVersion, WebLogicConfig Config)
    {
        public System.Collections.Concurrent.ConcurrentDictionary<string, byte[]> Documents { get; } = new(StringComparer.Ordinal);
    }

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
