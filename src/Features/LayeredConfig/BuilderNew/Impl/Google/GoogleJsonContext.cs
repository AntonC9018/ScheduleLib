using System.Text.Json.Serialization;
using Google.Apis.Auth.OAuth2;

namespace ScheduleLib.Application.Config;

/// <summary>Lets the settings that hold Google's own types be saved.</summary>
[JsonSerializable(typeof(ClientSecrets))]
internal sealed partial class GoogleJsonContext : JsonSerializerContext;
