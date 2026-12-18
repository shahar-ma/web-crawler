namespace UrlCrawler.Api;

/// <summary>
/// Marker type identifying this assembly as the API entry point.
/// </summary>
/// <remarks>
/// It has no members and is never implemented. Its only job is to give
/// <c>WebApplicationFactory&lt;IApiMarker&gt;</c> in the integration tests a public type in this
/// assembly to locate the application entry point, since top-level statements in
/// <c>Program.cs</c> do not produce a public <c>Program</c> class.
/// </remarks>
public interface IApiMarker;
