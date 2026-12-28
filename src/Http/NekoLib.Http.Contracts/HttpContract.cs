using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Reflection;

namespace NekoLib.Http.Contracts
{
    /// <summary>A required request property and its single wire source.</summary>
    public sealed class HttpBinding
    {
        internal enum Source { Route, Query, Body }

        internal Source From { get; }
        internal string Property { get; }
        internal string Name { get; }

        private HttpBinding(Source from, string property, string name)
        {
            From = from;
            Property = property ?? throw new ArgumentNullException(nameof(property));
            Name = name ?? throw new ArgumentNullException(nameof(name));
        }

        /// <summary>Maps a scalar property to a whole path placeholder.</summary>
        public static HttpBinding Route(string property, string name) => new(Source.Route, property, name);

        /// <summary>Maps a scalar property to a single required query value.</summary>
        public static HttpBinding Query(string property, string name) => new(Source.Query, property, name);

        /// <summary>Maps a property to the entire JSON request body.</summary>
        public static HttpBinding Body(string property) => new(Source.Body, property, "");
    }

    /// <summary>
    /// Explicit, reversible metadata for a relative route and named request properties.
    /// Register the single Endpoint instance in the client catalog and map this contract
    /// on the server. Existing endpoint delegates are never inspected.
    /// </summary>
    public sealed class HttpContract<TRequest, TResponse> where TRequest : class, new()
    {
        private readonly Dictionary<string, PropertyInfo> _routes = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, PropertyInfo> _queries = new(StringComparer.OrdinalIgnoreCase);
        private readonly PropertyInfo? _body;
        private readonly string[] _segments;

        /// <summary>Gets the shared absolute path pattern, without a query string.</summary>
        public string Template { get; }

        /// <summary>Gets the stable endpoint instance for catalog registration and dispatch.</summary>
        public HttpEndpoint<TRequest, TResponse> Endpoint { get; }

        /// <summary>Gets the expected JSON body type or null for a bodyless contract.</summary>
        public Type? BodyType => _body?.PropertyType;

        /// <summary>
        /// Validates whole-segment templates, public read/write properties, scalar
        /// types and one-to-one bindings before constructing the client endpoint.
        /// </summary>
        public HttpContract(string name, HttpMethod method, string template, params HttpBinding[] bindings)
        {
            if (method == null)
                throw new ArgumentNullException(nameof(method));
            if (bindings == null)
                throw new ArgumentNullException(nameof(bindings));
            if (string.IsNullOrEmpty(template) || template[0] != '/')
                throw new ArgumentException("A path beginning with / is required.", nameof(template));

            Template = template;
            _segments = template.Substring(1).Split('/');
            var placeholders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var segment in _segments)
            {
                if (segment.Length > 2 && segment[0] == '{' && segment[segment.Length - 1] == '}')
                {
                    var key = segment.Substring(1, segment.Length - 2);
                    if (!ValidName(key) || !placeholders.Add(key))
                        throw new ArgumentException("Invalid or duplicate placeholder.", nameof(template));
                }
                else if (!ValidName(segment))
                    throw new ArgumentException("Invalid literal path segment.", nameof(template));
            }

            var mapped = new HashSet<string>(StringComparer.Ordinal);
            foreach (var binding in bindings)
            {
                if (binding == null || !mapped.Add(binding.Property))
                    throw new ArgumentException("Each property must be bound once.", nameof(bindings));
                var property = typeof(TRequest).GetProperty(binding.Property, BindingFlags.Public | BindingFlags.Instance);
                if (property == null || property.GetGetMethod() == null || property.GetSetMethod() == null ||
                    property.GetIndexParameters().Length != 0)
                    throw new ArgumentException("A public read/write property is required.", nameof(bindings));

                if (binding.From == HttpBinding.Source.Body)
                {
                    if (_body != null || method == HttpMethod.Get || method == HttpMethod.Head)
                        throw new ArgumentException("Only one body is allowed, outside GET and HEAD.", nameof(bindings));
                    _body = property;
                    continue;
                }

                var type = property.PropertyType;
                if (!ValidName(binding.Name) || (type != typeof(string) && type != typeof(int) &&
                    type != typeof(long) && type != typeof(bool) && type != typeof(Guid)))
                    throw new ArgumentException("Invalid scalar name or type.", nameof(bindings));

                if (binding.From == HttpBinding.Source.Route)
                {
                    if (!placeholders.Remove(binding.Name))
                        throw new ArgumentException("Unknown or duplicate route binding.", nameof(bindings));
                    _routes.Add(binding.Name, property);
                }
                else
                {
                    if (_queries.ContainsKey(binding.Name))
                        throw new ArgumentException("Duplicate query binding.", nameof(bindings));
                    _queries.Add(binding.Name, property);
                }
            }
            if (placeholders.Count != 0)
                throw new ArgumentException("Every placeholder requires a binding.", nameof(bindings));

            Endpoint = HttpEndpoint.Create<TRequest, TResponse>(name, method, BuildUri,
                _body == null ? null : request => _body.GetValue(request));
        }

        /// <summary>
        /// Reconstructs the request from decoded scalar values and a deserialized body.
        /// The lookup functions must return null for absent or ambiguous values.
        /// Invalid input raises FormatException before handler dispatch.
        /// </summary>
        public TRequest Bind(Func<string, string?> route, Func<string, string?> query, object? body)
        {
            if (route == null)
                throw new ArgumentNullException(nameof(route));
            if (query == null)
                throw new ArgumentNullException(nameof(query));

            var request = new TRequest();
            foreach (var pair in _routes)
            {
                var value = route(pair.Key);
                ValidateSegment(value);
                pair.Value.SetValue(request, Parse(pair.Value.PropertyType, value));
            }
            foreach (var pair in _queries)
                pair.Value.SetValue(request, Parse(pair.Value.PropertyType, query(pair.Key)));

            if (_body != null)
            {
                if (!_body.PropertyType.IsInstanceOfType(body))
                    throw new FormatException("A matching non-null request body is required.");
                _body.SetValue(request, body);
            }
            else if (body != null)
                throw new FormatException("Unexpected body.");

            return request;
        }

        private RelativeUri BuildUri(TRequest request)
        {
            var uri = RelativeUriBuilder.Create();
            foreach (var segment in _segments)
            {
                if (segment[0] != '{')
                    uri.AppendPathSegment(segment);
                else
                {
                    var value = Format(_routes[segment.Substring(1, segment.Length - 2)], request);
                    ValidateSegment(value);
                    uri.AppendPathSegment(value);
                }
            }
            foreach (var pair in _queries)
                uri.AddQuery(pair.Key, Format(pair.Value, request));
            return uri.Build();
        }

        private static string Format(PropertyInfo property, TRequest request)
        {
            var value = property.GetValue(request) ?? throw new FormatException("Missing required scalar.");
            if (value is bool flag)
                return flag ? "true" : "false";
            return Convert.ToString(value, CultureInfo.InvariantCulture)!;
        }

        private static object Parse(Type type, string? value)
        {
            if (value == null)
                throw new FormatException("A unique scalar value is required.");
            if (type == typeof(string))
                return value;
            // Numeric and Boolean parsers can silently ignore trailing NULs.
            if (value.IndexOf('\0') >= 0)
                throw new FormatException("Invalid scalar value.");
            if (type == typeof(int) && int.TryParse(value, NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out var i))
                return i;
            if (type == typeof(long) && long.TryParse(value, NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out var l))
                return l;
            if (type == typeof(bool) && bool.TryParse(value, out var b))
                return b;
            if (type == typeof(Guid) && Guid.TryParseExact(value, "D", out var guid))
                return guid;
            throw new FormatException("Invalid scalar value.");
        }

        private static bool ValidName(string name) => name.Length != 0 && name.All(c =>
            (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
            (c >= '0' && c <= '9') || c == '-' || c == '_');

        private static void ValidateSegment(string? value)
        {
            // Path normalization and encoded slashes vary across URI and routing stacks.
            if (string.IsNullOrWhiteSpace(value) || value == "." || value == ".." ||
                value!.IndexOfAny(new[] { '/', '\\', '%', '\0' }) >= 0)
                throw new FormatException("Ambiguous route segment.");
        }
    }
}
