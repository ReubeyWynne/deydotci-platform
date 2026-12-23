using System.Globalization;
using Deydotci.Web.Client;

namespace Deydotci.Web.Ui;

/// <summary>
/// A submitted form. It checks only that each value has the right shape. The API decides whether the value is allowed.
/// </summary>
public sealed class FormInput(IFormCollection form)
{
    /// <summary>ASP.NET Core calls this for a route that takes a form. A request without one is a bad request.</summary>
    public static async ValueTask<FormInput?> BindAsync(HttpContext http) =>
        http.Request.HasFormContentType ? new(await http.Request.ReadFormAsync(http.RequestAborted)) : null;

    public string Text(string name) => form[name].ToString();

    public string Id(string name) => Text(name) is { Length: > 0 } id ? id : throw new RefusedException("The form has an invalid ID.");

    public DateOnly? Date(string name) => string.IsNullOrWhiteSpace(Text(name)) ? null
        : DateOnly.TryParseExact(Text(name), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date
        : throw new RefusedException("The form has an invalid date.");

    public DateOnly RequiredDate(string name) => Date(name) ?? throw new RefusedException("Choose a date.");

    public TimeOnly Time(string name) =>
        TimeOnly.TryParseExact(Text(name), ["HH:mm", "HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time
        : throw new RefusedException("Enter a time as hours and minutes, such as 09:30.");

    public int? Number(string name) => string.IsNullOrWhiteSpace(Text(name)) ? null
        : int.TryParse(Text(name), CultureInfo.InvariantCulture, out var number) ? number
        : throw new RefusedException("The form has an invalid number.");

    public double Decimal(string name) => decimal.TryParse(Text(name), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number) ? (double)number
        : throw new RefusedException("The form has an invalid number.");

    /// <summary>Reads a choice by its name. Enum.TryParse also accepts numbers, so this refuses any value that isn't a known name.</summary>
    public T Choice<T>(string name) where T : struct, Enum =>
        Enum.GetNames<T>().Contains(Text(name)) ? Enum.Parse<T>(Text(name)) : throw new RefusedException("The form has an invalid choice.");
}
