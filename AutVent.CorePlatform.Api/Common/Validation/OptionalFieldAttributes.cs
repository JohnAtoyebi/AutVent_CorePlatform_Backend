using System.ComponentModel.DataAnnotations;

namespace AutVent.CorePlatform.Api.Common.Validation;

/// <summary>
/// An email address, or blank. On updates a blank value clears the field, so it must pass validation.
/// </summary>
public sealed class OptionalEmailAddressAttribute : ValidationAttribute
{
    private static readonly EmailAddressAttribute Inner = new();

    public OptionalEmailAddressAttribute() : base("Enter a valid email address or leave it blank.") { }

    public override bool IsValid(object? value) =>
        value is null || (value is string s && (string.IsNullOrWhiteSpace(s) || Inner.IsValid(s.Trim())));
}

/// <summary>A phone number, or blank. On updates a blank value clears the field.</summary>
public sealed class OptionalPhoneAttribute : ValidationAttribute
{
    private static readonly PhoneAttribute Inner = new();

    public OptionalPhoneAttribute() : base("Enter a valid phone number or leave it blank.") { }

    public override bool IsValid(object? value) =>
        value is null || (value is string s && (string.IsNullOrWhiteSpace(s) || Inner.IsValid(s.Trim())));
}

/// <summary>Update semantics for optional text: null keeps the saved value, blank clears it.</summary>
public static class OptionalText
{
    /// <summary>The value to store for a field the request sent: trimmed, or null when blank.</summary>
    public static string? Clean(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
