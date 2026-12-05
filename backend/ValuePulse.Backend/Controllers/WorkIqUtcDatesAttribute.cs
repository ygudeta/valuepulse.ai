using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Formatters;
using Microsoft.Extensions.Options;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// WorkIQ stores every time as UTC, but Postgres hands them back with Kind=Unspecified, so the default serializer
/// wrote them without a "Z" and browsers read them as local time (a file saved at 14:00 UTC showed "14:00" in
/// New York). This writes the controller's DateTimes with an explicit UTC offset: files, versions, comments,
/// requests, templates, sync entries.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class WorkIqUtcDatesAttribute : Attribute, IResultFilter
{
    private static SystemTextJsonOutputFormatter? formatter;

    public void OnResultExecuting(ResultExecutingContext context)
    {
        // strings keep the plain-text formatter; only objects go through JSON
        if (context.Result is not ObjectResult { Value: not null and not string } result) return;
        formatter ??= Create(context.HttpContext.RequestServices.GetRequiredService<IOptions<JsonOptions>>().Value.JsonSerializerOptions);
        result.Formatters.Clear();
        result.Formatters.Add(formatter);
    }

    public void OnResultExecuted(ResultExecutedContext context) { }

    private static SystemTextJsonOutputFormatter Create(JsonSerializerOptions app)
    {
        var o = new JsonSerializerOptions(app);
        o.Converters.Insert(0, new UtcDateTimeConverter());
        return new SystemTextJsonOutputFormatter(o);
    }

    private sealed class UtcDateTimeConverter : JsonConverter<DateTime>
    {
        public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.GetDateTime();

        public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.Kind switch
            {
                DateTimeKind.Utc => value,
                DateTimeKind.Local => value.ToUniversalTime(),
                _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
            });
    }
}
