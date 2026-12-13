namespace RoNCT.App.Services;

/// <summary>
/// Pages implement this so the language buttons can re-text them in place;
/// pages are cached, so ApplyLanguage must refresh every label it owns.
/// </summary>
public interface ILocalizablePage
{
    void ApplyLanguage();
}
