using Anton.Utilities.DependencyInjection.ScopePlans;
using System.Net;
using System.Text;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Auth.OAuth2.Flows;
using Google.Apis.Auth.OAuth2.Responses;
using Google.Apis.Drive.v3;
using Google.Apis.Http;
using Google.Apis.Services;
using Google.Apis.Util.Store;
using Microsoft.Extensions.DependencyInjection;
using ScheduleLib.Application.Config;
using ScheduleLib.Cli;

public sealed class GoogleDriveProviderTests
{
    private readonly record struct DriveRequest(string Method, string Uri, string Body);

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task AmbiguousFolderStopsPreviewAndApplyBeforeListingOrMutation(bool apply, bool splitPages)
    {
        using var temp = new TestTempDirectory("schedulelib-tests");
        var directory = temp.Path;
        Directory.CreateDirectory(directory);
        var call = 0;
        using var handler = new Transport((request, _) =>
        {
            Assert.Equal(expected: HttpMethod.Get, actual: request.Method);
            if (request.RequestUri!.AbsolutePath.EndsWith("/about", StringComparison.Ordinal))
            {
                return Task.FromResult(Json("{\"user\":{\"permissionId\":\"account\"}}"));
            }

            Assert.Contains(
                expectedSubstring: "mimeType",
                actualString: Uri.UnescapeDataString(request.RequestUri.Query));
            call++;
            if (!splitPages)
            {
                return Task.FromResult(Json(
                    "{\"files\":[{\"id\":\"one\",\"name\":\"Configured\"},{\"id\":\"two\",\"name\":\"Configured\"}]}"));
            }

            var responseBody = call == 1
                ? "{\"nextPageToken\":\"next\",\"files\":[{\"id\":\"one\",\"name\":\"Configured\"}]}"
                : "{\"files\":[{\"id\":\"two\",\"name\":\"Configured\"}]}";
            return Task.FromResult(Json(responseBody));
        });
        using var service = Service(handler);
        using var provider = new GoogleDriveSyncProvider(service);
        try
        {
            await Assert.ThrowsAsync<GoogleDriveSyncProvider.DuplicateDriveFolderNameException>(() => DriveSync.Run(
                provider,
                folderName: "Configured",
                [],
                apply,
                default,
                lockRoot: directory));
            var expectedCallCount = splitPages ? 2 : 1;
            Assert.Equal(expected: expectedCallCount, actual: call);
            if (splitPages)
            {
                Assert.Contains(expectedSubstring: "pageToken=next", actualString: handler.Requests.Last().Uri);
            }

            Assert.All(handler.Requests, x => Assert.Equal(expected: "GET", actual: x.Method));
            Assert.Empty(Directory.GetFiles(
                path: directory,
                searchPattern: "*.json",
                SearchOption.AllDirectories));
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FolderLookupScansRemainingPagesForSingleOrMissingMatch(bool found)
    {
        var call = 0;
        using var handler = new Transport((_, _) =>
        {
            call++;
            if (call == 1)
            {
                return Task.FromResult(Json("{\"nextPageToken\":\"next\",\"files\":[]}"));
            }

            var responseBody = found
                ? "{\"files\":[{\"id\":\"only\",\"name\":\"Configured\"}]}"
                : "{\"files\":[]}";
            return Task.FromResult(Json(responseBody));
        });
        using var service = Service(handler);
        using var provider = new GoogleDriveSyncProvider(service);
        if (found)
        {
            Assert.Equal(expected: "only", actual: (await provider.FindFolder("Configured", default)).Id);
        }
        else
        {
            var error = await Assert.ThrowsAsync<GoogleDriveSyncProvider.DriveFolderNotFoundException>(() =>
                provider.FindFolder("Configured", default));
            Assert.Equal(expected: "Configured", actual: error.FolderName);
        }

        Assert.Equal(expected: 2, actual: call);
        Assert.Contains(expectedSubstring: "pageToken=next", actualString: handler.Requests.Last().Uri);
    }

    [Theory]
    [InlineData("create", HttpStatusCode.ServiceUnavailable)]
    [InlineData("update", HttpStatusCode.BadRequest)]
    [InlineData("delete", HttpStatusCode.ServiceUnavailable)]
    [InlineData("create", HttpStatusCode.Unauthorized)]
    public async Task ProductionMutationsSendExactlyOnceAndSurfaceHttpFailure(string action, HttpStatusCode status)
    {
        using var handler = new Transport((request, _) =>
        {
            var errorBody = $"{{\"error\":{{\"code\":{(int) status},\"message\":\"Rejected\"}}}}";
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(
                    errorBody,
                    Encoding.UTF8,
                    "application/json"),
            });
        });
        using var service = Service(handler);
        using var provider = new GoogleDriveSyncProvider(service);

        using var input = new MemoryStream("artifact bytes"u8.ToArray());
        await Assert.ThrowsAsync<Google.GoogleApiException>(async () =>
        {
            if (action == "delete")
            {
                await provider.Delete("remote", default);
            }
            else if (action == "create")
            {
                await provider.Create(
                    folderId: "folder",
                    name: "schedule.pdf",
                    input,
                    default);
            }
            else
            {
                await provider.Update(
                    "remote",
                    input,
                    default);
            }
        });
        Assert.Single(handler.Requests);
        Assert.Equal(
            expected: action switch
            {
                "create" => "POST",
                "update" => "PATCH",
                _ => "DELETE",
            },
            actual: handler.Requests[0].Method);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProductionCreateLostOrCancelledResponseHasNoReplay(bool cancel)
    {
        using var handler = new Transport((_, _) =>
            cancel ? throw new OperationCanceledException() : throw new HttpRequestException("Response lost"));
        using var service = Service(handler);
        using var provider = new GoogleDriveSyncProvider(service);
        using var input = new MemoryStream([1, 2, 3]);
        if (cancel)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.Create(
                folderId: "folder",
                name: "schedule.pdf",
                input,
                default));
        }
        else
        {
            await Assert.ThrowsAnyAsync<HttpRequestException>(() => provider.Create(
                folderId: "folder",
                name: "schedule.pdf",
                input,
                default));
        }

        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task ProductionMultipartUploadsIncludeMetadataAndBytesAndRequireReturnedId()
    {
        using var handler = new Transport((_, _) =>
        {
            return Task.FromResult(Json("{\"id\":\"created-id\"}"));
        });
        using var service = Service(handler);
        using var provider = new GoogleDriveSyncProvider(service);

        using var input = new MemoryStream("fixture artifact bytes"u8.ToArray());
        Assert.Equal(
            expected: "created-id",
            actual: await provider.Create(
                folderId: "folder-id",
                name: "schedule.pdf",
                input,
                default));
        var sent = Assert.Single(handler.Requests);
        Assert.Contains(expectedSubstring: "uploadType=multipart", actualString: sent.Uri);
        Assert.Contains(expectedSubstring: "\"name\":\"schedule.pdf\"", actualString: sent.Body);
        Assert.Contains(expectedSubstring: "\"parents\":[\"folder-id\"]", actualString: sent.Body);
        Assert.Contains(expectedSubstring: "fixture artifact bytes", actualString: sent.Body);
        using var missingHandler = new Transport((_, _) =>
        {
            return Task.FromResult(Json("{}"));
        });
        using var missingService = Service(missingHandler);
        using var missing = new GoogleDriveSyncProvider(missingService);
        using var missingInput = new MemoryStream([1]);
        await Assert.ThrowsAsync<IOException>(() => missing.Create(
            folderId: "folder",
            name: "name",
            missingInput,
            default));
    }

    [Fact]
    public async Task ProductionReadsActualIdentityEscapesFolderNamesAndFollowsFilePagination()
    {
        var call = 0;
        using var handler = new Transport((_, _) => Task.FromResult(
            Json(
                ++call switch
                {
                    1 => "{\"user\":{\"permissionId\":\"account-id\",\"emailAddress\":\"actual@example.test\"}}",
                    2 => "{\"files\":[{\"id\":\"folder-id\",\"name\":\"Actual folder\"}]}",
                    3 => "{\"nextPageToken\":\"next\",\"files\":[{\"id\":\"one\",\"name\":\"a.pdf\"}]}",
                    _ => "{\"files\":[{\"id\":\"two\",\"name\":\"b.pdf\"}]}",
                })));
        using var service = Service(handler);
        using var provider = new GoogleDriveSyncProvider(service);
        var account = await provider.GetAccount(default);
        Assert.Equal(expected: "account-id", actual: account.Id);
        Assert.Equal(expected: "actual@example.test", actual: account.Email);
        Assert.Equal(expected: "folder-id", actual: (await provider.FindFolder("O'Brien", default)).Id);
        Assert.Equal(expected: 2, actual: (await provider.ListFiles("folder-id", default)).Count);

        var folderQueryUri = Uri.UnescapeDataString(handler.Requests[1].Uri);
        Assert.Contains(expectedSubstring: "O\\'Brien", actualString: folderQueryUri);
        Assert.Contains(expectedSubstring: "pageToken=next", actualString: handler.Requests[3].Uri);
        Assert.All(handler.Requests, x => Assert.Equal(expected: "GET", actual: x.Method));
    }

    [Theory]
    [InlineData(
        "read-sent-real-deadline",
        5,
        "failed",
        1,
        0)]
    [InlineData(
        "write-sent-real-deadline",
        6,
        "partial",
        5,
        0)]
    [InlineData(
        "expired-refresh-real-deadline",
        5,
        "failed",
        0,
        1)]
    [InlineData(
        "apply-expired-refresh-real-deadline",
        5,
        "failed",
        4,
        1)]
    [InlineData(
        "apply-after-create-expired-refresh-real-deadline",
        6,
        "partial",
        5,
        1)]
    [InlineData(
        "expired-refresh-real-cancel",
        130,
        "cancelled",
        0,
        -1)]
    [InlineData(
        "apply-expired-refresh-real-cancel",
        130,
        "cancelled",
        4,
        -1)]
    [InlineData(
        "apply-after-create-expired-refresh-real-cancel",
        130,
        "cancelled",
        5,
        -1)]
    [InlineData(
        "expired-refresh-timeout",
        5,
        "failed",
        0,
        3)]
    [InlineData(
        "expired-refresh-connection",
        5,
        "failed",
        0,
        1)]
    [InlineData(
        "expired-refresh-unavailable",
        5,
        "failed",
        0,
        3)]
    [InlineData(
        "expired-refresh-cancel",
        130,
        "cancelled",
        0,
        -1)]
    [InlineData(
        "apply-expired-refresh-timeout",
        5,
        "failed",
        4,
        3)]
    [InlineData(
        "apply-expired-refresh-connection",
        5,
        "failed",
        4,
        1)]
    [InlineData(
        "apply-expired-refresh-unavailable",
        5,
        "failed",
        4,
        3)]
    [InlineData(
        "apply-expired-refresh-cancel",
        130,
        "cancelled",
        4,
        -1)]
    [InlineData(
        "apply-after-create-expired-refresh-timeout",
        6,
        "partial",
        5,
        3)]
    [InlineData(
        "apply-after-create-expired-refresh-connection",
        6,
        "partial",
        5,
        1)]
    [InlineData(
        "apply-after-create-expired-refresh-unavailable",
        6,
        "partial",
        5,
        3)]
    [InlineData(
        "apply-after-create-expired-refresh-cancel",
        130,
        "cancelled",
        5,
        -1)]
    [InlineData(
        "preview-401",
        4,
        "failed",
        1,
        0)]
    [InlineData(
        "apply-401",
        4,
        "failed",
        5,
        0)]
    [InlineData(
        "expired",
        4,
        "failed",
        0,
        1)]
    [InlineData(
        "apply-expired",
        4,
        "failed",
        4,
        1)]
    [InlineData(
        "refresh-success",
        0,
        "applied",
        1,
        1)]
    [InlineData(
        "read-cancel",
        130,
        "cancelled",
        1,
        0)]
    [InlineData(
        "write-cancel",
        130,
        "cancelled",
        5,
        0)]
    [InlineData(
        "read-timeout",
        5,
        "failed",
        1,
        0)]
    [InlineData(
        "write-timeout",
        6,
        "partial",
        5,
        0)]
    [InlineData(
        "connection",
        5,
        "failed",
        1,
        0)]
    public async Task ProductionHttpFailuresHaveCorrectCliResults(
        string scenario,
        int exit,
        string status,
        int driveRequests,
        int tokenRequests)
    {
        using var temp = new TestTempDirectory("schedulelib-tests");
        var directory = temp.Path;
        Directory.CreateDirectory(directory);
        var original = Console.Out;
        var originalError = Console.Error;
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        using var cancellation = new CancellationTokenSource();
        UserCredential? credential = null;
        using var handler = new Transport(async (request, requestToken) =>
        {
            // The API HttpClient cancels the interceptor's linked token when its deadline
            // expires. Wait on that real token inside OAuth; do not synthesize an exception.
            bool WaitsForRealOAuthToken()
            {
                if (request.RequestUri!.Host != "oauth2.googleapis.com")
                {
                    return false;
                }

                if (scenario.EndsWith("real-deadline", StringComparison.Ordinal))
                {
                    return true;
                }

                if (scenario.EndsWith("real-cancel", StringComparison.Ordinal))
                {
                    return true;
                }

                return false;
            }

            if (WaitsForRealOAuthToken())
            {
                if (scenario.EndsWith("real-cancel", StringComparison.Ordinal))
                {
                    cancellation.Cancel();
                }

                await Task.Delay(Timeout.Infinite, requestToken);
                throw new Xunit.Sdk.XunitException("Refresh must be interrupted before the API request is sent.");
            }

            if (request.RequestUri!.Host == "oauth2.googleapis.com")
            {
                if (scenario.Contains("expired-refresh", StringComparison.Ordinal))
                {
                    if (scenario.EndsWith("unavailable", StringComparison.Ordinal))
                    {
                        return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                        {
                            Content = new StringContent(
                                "{\"error\":\"temporarily_unavailable\",\"error_description\":\"private-provider-diagnostic\"}",
                                Encoding.UTF8,
                                "application/json"),
                        };
                    }

                    if (scenario.EndsWith("connection", StringComparison.Ordinal))
                    {
                        throw new HttpRequestException("private-provider-diagnostic");
                    }

                    if (scenario.EndsWith("cancel", StringComparison.Ordinal))
                    {
                        cancellation.Cancel();
                        throw new OperationCanceledException(cancellation.Token);
                    }

                    throw new TaskCanceledException("private-provider-diagnostic", new TimeoutException());
                }

                if (scenario == "refresh-success")
                {
                    return Json("{\"access_token\":\"fresh\",\"expires_in\":3600,\"token_type\":\"Bearer\"}");
                }

                return new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    Content = new StringContent(
                        "{\"error\":\"invalid_grant\",\"error_description\":\"private-provider-diagnostic\"}",
                        Encoding.UTF8,
                        "application/json"),
                };
            }

            bool IsSentRequestHeldUntilDeadline()
            {
                if (scenario == "read-sent-real-deadline")
                {
                    return true;
                }
                if (scenario != "write-sent-real-deadline")
                {
                    return false;
                }

                if (request.Method == HttpMethod.Post)
                {
                    return true;
                }

                return false;
            }

            if (IsSentRequestHeldUntilDeadline())
            {
                await Task.Delay(Timeout.Infinite, requestToken);
                throw new Xunit.Sdk.XunitException("The sent API request must time out.");
            }

            bool IsSentRequestCancelled()
            {
                if (scenario == "read-cancel")
                {
                    return true;
                }
                if (scenario != "write-cancel")
                {
                    return false;
                }

                if (request.Method == HttpMethod.Post)
                {
                    return true;
                }

                return false;
            }

            if (IsSentRequestCancelled())
            {
                cancellation.Cancel();
                throw new OperationCanceledException(cancellation.Token);
            }

            bool IsSentRequestTimedOut()
            {
                if (scenario == "read-timeout")
                {
                    return true;
                }
                if (scenario != "write-timeout")
                {
                    return false;
                }

                if (request.Method == HttpMethod.Post)
                {
                    return true;
                }

                return false;
            }

            if (IsSentRequestTimedOut())
            {
                throw new TaskCanceledException("private-provider-diagnostic", new TimeoutException());
            }

            if (scenario == "connection")
            {
                throw new HttpRequestException("private-provider-diagnostic");
            }

            bool IsUnauthorizedRequest()
            {
                if (scenario == "preview-401")
                {
                    return true;
                }
                if (scenario != "apply-401")
                {
                    return false;
                }

                if (request.Method == HttpMethod.Post)
                {
                    return true;
                }

                return false;
            }

            if (IsUnauthorizedRequest())
            {
                return new HttpResponseMessage(HttpStatusCode.Unauthorized)
                {
                    Content = new StringContent(
                        "{\"error\":{\"code\":401,\"message\":\"rejected\"}}",
                        Encoding.UTF8,
                        "application/json"),
                };
            }

            if (request.RequestUri.AbsolutePath.EndsWith("/about", StringComparison.Ordinal))
            {
                return Json("{\"user\":{\"permissionId\":\"account\"}}");
            }

            if (request.Method == HttpMethod.Post)
            {
                if (scenario.StartsWith("apply-after-create-expired", StringComparison.Ordinal))
                {
                    credential!.Token.IssuedUtc = DateTime.UtcNow.AddHours(-2);
                }

                return Json("{\"id\":\"created\"}");
            }
            var folderQuery = Uri.UnescapeDataString(request.RequestUri.Query)
                .Contains("mimeType", StringComparison.Ordinal);

            if (!folderQuery)
            {
                if (scenario.StartsWith("apply-expired", StringComparison.Ordinal))
                {
                    credential!.Token.IssuedUtc = DateTime.UtcNow.AddHours(-2);
                }
            }
            // One create then stop on failures; success uses an empty remote/local plan.
            var responseBody = folderQuery
                ? "{\"files\":[{\"id\":\"folder\",\"name\":\"Configured\"}]}"
                : "{\"files\":[]}";
            return Json(
                responseBody);
        });
        using var flow = new GoogleAuthorizationCodeFlow(
            new GoogleAuthorizationCodeFlow.Initializer
            {
                ClientSecrets = new ClientSecrets
                {
                    ClientId = "fixture",
                    ClientSecret = "fixture",
                },
                HttpClientFactory = new Factory(handler),
            });
        credential = new UserCredential(
            flow,
            "fixture",
            new TokenResponse
            {
                AccessToken = "fixture",
                RefreshToken = "fixture",
                ExpiresInSeconds = 3600,
                IssuedUtc = scenario.StartsWith("expired", StringComparison.Ordinal)
                    ? DateTime.UtcNow.AddHours(-2)
                    : DateTime.UtcNow,
            });
        using var service = new DriveService(
            new BaseClientService.Initializer
            {
                HttpClientFactory = new Factory(handler),
                HttpClientInitializer = credential,
                ApplicationName = "fixture",
                DefaultExponentialBackOffPolicy = ExponentialBackOffPolicy.None,
            });
        if (scenario.EndsWith("real-deadline", StringComparison.Ordinal))
        {
            service.HttpClient.Timeout = TimeSpan.FromMilliseconds(200);
        }

        using var provider = new GoogleDriveSyncProvider(service);
        // Successful refresh and mutation are also exercised directly without generating a second bundle.
        if (scenario == "refresh-success")
        {
            credential.Token.IssuedUtc = DateTime.UtcNow.AddHours(-2);
            using var input = new MemoryStream([1]);
            Assert.Equal(
                expected: "created",
                actual: await provider.Create(
                    folderId: "folder",
                    name: "a.pdf",
                    input,
                    default));
            Assert.Equal(
                expected: driveRequests,
                actual: handler.Requests.Count(x => new Uri(x.Uri).Host != "oauth2.googleapis.com"));
            Assert.Equal(
                expected: tokenRequests,
                actual: handler.Requests.Count(x => new Uri(x.Uri).Host == "oauth2.googleapis.com"));
            Directory.Delete(directory, true);
            return;
        }
        try
        {
            Console.SetOut(stdout);
            Console.SetError(stderr);
            var actual = await new DriveFixture(provider).Publish(
                new()
                {
                    NoCache = true,
                    DataDirectory = Path.Combine(AppContext.BaseDirectory, "fixtures"),
                },
                new()
                {
                    Profile = TestProfiles.Owner,
                },
                new()
                {
                    Directory = directory,
                },
                new()
                {
                    Json = true,
                },
                new()
                {
                    Apply = scenario.StartsWith("apply", StringComparison.Ordinal)
                        || scenario.StartsWith("write-", StringComparison.Ordinal),
                },
                cancellation.Token);
            Assert.Equal(expected: exit, actual: actual);
            using var json = System.Text.Json.JsonDocument.Parse(stdout.ToString());
            Assert.Equal(
                expected: status,
                actual: json.RootElement.GetProperty("status")
                    .GetString());
            if (scenario.StartsWith("apply", StringComparison.Ordinal)
                || scenario.StartsWith("write-", StringComparison.Ordinal))
            {
                var outcomes = json.RootElement.GetProperty("data")
                    .GetProperty("outcomes")
                    .EnumerateArray()
                    .ToArray();
                var completed = scenario.StartsWith("apply-after-create-expired", StringComparison.Ordinal) ? 1 : 0;
                Assert.All(
                    outcomes.Take(completed),
                    x => Assert.Equal(
                        expected: "completed",
                        actual: x.GetProperty("state")
                            .GetString()));

                bool IsOutcomeUncertain()
                {
                    if (scenario.StartsWith("write-", StringComparison.Ordinal))
                    {
                        return true;
                    }

                    if (scenario.EndsWith("refresh-cancel", StringComparison.Ordinal))
                    {
                        return true;
                    }

                    if (scenario.EndsWith("real-cancel", StringComparison.Ordinal))
                    {
                        return true;
                    }

                    return false;
                }

                var expectedState = IsOutcomeUncertain() ? "uncertain" : "failed";
                var completedState = outcomes[completed].GetProperty("state")
                    .GetString();
                Assert.Equal(
                    expected: expectedState,
                    actual: completedState);
                Assert.All(
                    outcomes.Skip(completed + 1),
                    x => Assert.Equal(
                        expected: "not-attempted",
                        actual: x.GetProperty("state")
                            .GetString()));
            }
            if (scenario.Contains("expired-refresh", StringComparison.Ordinal))
            {
                Assert.DoesNotContain(expectedSubstring: "auth login google", actualString: stdout.ToString() + stderr);
                Assert.Equal(expected: "fixture", actual: credential.Token.RefreshToken);
            }
            if (exit == 4)
            {
                Assert.Contains(expectedSubstring: "auth login google", actualString: stderr.ToString());
            }

            Assert.DoesNotContain(
                expectedSubstring: "private-provider-diagnostic",
                actualString: stdout.ToString() + stderr);
            Assert.Equal(
                expected: driveRequests,
                actual: handler.Requests.Count(x => new Uri(x.Uri).Host != "oauth2.googleapis.com"));
            if (scenario.Contains("real-", StringComparison.Ordinal))
            {
                int ExpectedMutationRequests()
                {
                    if (scenario.StartsWith("apply-after-create", StringComparison.Ordinal))
                    {
                        return 1;
                    }

                    if (scenario == "write-sent-real-deadline")
                    {
                        return 1;
                    }

                    return 0;
                }

                Assert.Equal(
                    expected: ExpectedMutationRequests(),
                    actual: handler.Requests.Count(x =>
                        new Uri(x.Uri).Host != "oauth2.googleapis.com" && x.Method != "GET"));
            }

            var refreshes = handler.Requests.Count(x => new Uri(x.Uri).Host == "oauth2.googleapis.com");
            // SDK refresh cancellation races its timeout retry loop; API sends remain exact.
            if (tokenRequests == -1)
            {
                Assert.InRange(
                    actual: refreshes,
                    low: 1,
                    high: 3);
            }
            else
            {
                Assert.Equal(expected: tokenRequests, actual: refreshes);
            }
        }
        finally
        {
            Console.SetOut(original);
            Console.SetError(originalError);
            Directory.Delete(directory, true);
        }
    }

    [Theory]
    [InlineData("Unrelated credential invariant.")]
    [InlineData("The access token has expired and could not be refreshed. Errors: timeout, timeout, timeout")]
    public async Task UnrelatedCredentialInvalidOperationIsNotAuthenticationFailure(string message)
    {
        using var handler = new Transport((_, _) => throw new Xunit.Sdk.XunitException("Request must not be sent."));
        using var service = Service(handler);
        service.HttpClient.MessageHandler.Credential = new BrokenCredential(message);
        using var provider = new GoogleDriveSyncProvider(service);
        using var input = new MemoryStream([1]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.Create(
            folderId: "folder",
            name: "a.pdf",
            input,
            default));
        Assert.Empty(handler.Requests);
    }

    private sealed class BrokenCredential(string message) : IHttpExecuteInterceptor
    {
        public Task InterceptAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => throw new InvalidOperationException(message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("https://www.googleapis.com/auth/drive")]
    [InlineData("")]
    public async Task SdkRefreshPersistsOmittedScopesAndHonorsExplicitGrants(string? responseScope)
    {
        using var temp = new TestTempDirectory("schedulelib-tests");
        var directory = temp.Path;
        Directory.CreateDirectory(directory);
        using var handler = new Transport((request, _) =>
        {
            if (request.RequestUri!.Host != "oauth2.googleapis.com")
            {
                return Task.FromResult(Json("{\"id\":\"created\"}"));
            }

            var scopeField = responseScope is null ? "" : $",\"scope\":\"{responseScope}\"";
            var tokenResponse =
                $"{{\"access_token\":\"fresh\",\"expires_in\":3600,\"token_type\":\"Bearer\"{scopeField}}}";
            return Task.FromResult(Json(tokenResponse));
        });
        using var tokens = new SdkTokens(handler);
        using var auth = new GoogleAuthentication(directory, tokens);
        using var services = new ServiceCollection().BuildServiceProvider();
        try
        {
            await auth.Login("fixture", services)
                .WithCredentials(AuthConfig)
                .Execute(default);
            var credential = await auth.Resolve(
                new GoogleCredentialRequest(
                    AuthConfig,
                    GoogleAuthentication.LoginScopes,
                    "fixture",
                    services),
                default);
            credential.Token.IssuedUtc = DateTime.UtcNow.AddHours(-2);
            using var service = CredentialService(handler, credential);
            using var provider = new GoogleDriveSyncProvider(service);
            using var input = new MemoryStream([1]);
            Assert.Equal(
                expected: "created",
                actual: await provider.Create(
                    folderId: "folder",
                    name: "a.pdf",
                    input,
                    default));
            var expected = responseScope ?? string.Join(' ', GoogleAuthentication.LoginScopes);
            Assert.Equal(expected: expected, actual: credential.Token.Scope);
            var file = Assert.Single(Directory.GetFiles(
                path: directory,
                searchPattern: "*.json",
                SearchOption.AllDirectories));
            var persisted = await new AtomicTokenStore(file).GetAsync<TokenResponse>("fixture");
            Assert.Equal(expected: expected, actual: persisted.Scope);
            Assert.Equal(expected: "refresh", actual: persisted.RefreshToken);
            if (responseScope is null)
            {
                var second = await auth.Resolve(
                    new GoogleCredentialRequest(
                        AuthConfig,
                        GoogleAuthentication.LoginScopes,
                        "fixture",
                        services),
                    default);
                Assert.Equal(expected: expected, actual: second.Token.Scope);
                Assert.Equal(expected: "fresh", actual: second.Token.AccessToken);
                using var secondService = CredentialService(handler, second);
                using var secondProvider = new GoogleDriveSyncProvider(secondService);
                using var secondInput = new MemoryStream([2]);
                Assert.Equal(
                    expected: "created",
                    actual: await secondProvider.Create(
                        folderId: "folder",
                        name: "b.pdf",
                        secondInput,
                        default));
            }
            else
            {
                await Assert.ThrowsAsync<AuthenticationRequiredException>(() =>
                    auth.Resolve(
                        new GoogleCredentialRequest(
                            AuthConfig,
                            GoogleAuthentication.LoginScopes,
                            "fixture",
                            services),
                        default));
            }

            var expectedDriveRequests = responseScope is null ? 2 : 1;
            Assert.Equal(
                expected: expectedDriveRequests,
                actual: handler.Requests.Count(x => new Uri(x.Uri).Host != "oauth2.googleapis.com"));
            Assert.Single(handler.Requests.Where(x => new Uri(x.Uri).Host == "oauth2.googleapis.com"));
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Theory]
    [InlineData(
        "planning",
        4,
        0,
        0)]
    [InlineData(
        "first-mutation",
        4,
        4,
        0)]
    [InlineData(
        "after-completed",
        6,
        5,
        1)]
    public async Task ExpiryAfterResolutionWithoutRefreshTokenFailsBeforeSending(
        string stage,
        int exit,
        int readsAndWrites,
        int writes)
    {
        using var temp = new TestTempDirectory("schedulelib-tests");
        var directory = temp.Path;
        Directory.CreateDirectory(directory);
        var original = Console.Out;
        var originalError = Console.Error;
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        UserCredential? credential = null;
        using var handler = new Transport((request, _) =>
        {
            Assert.NotEqual(expected: "oauth2.googleapis.com", actual: request.RequestUri!.Host);
            if (request.RequestUri.AbsolutePath.EndsWith("/about", StringComparison.Ordinal))
            {
                return Task.FromResult(Json("{\"user\":{\"permissionId\":\"account\"}}"));
            }

            if (request.Method == HttpMethod.Delete)
            {
                credential!.Token.IssuedUtc = DateTime.UtcNow.AddHours(-2);

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
            }
            var folderQuery = Uri.UnescapeDataString(request.RequestUri.Query)
                .Contains("mimeType", StringComparison.Ordinal);

            if (!folderQuery && stage == "first-mutation")
            {
                credential!.Token.IssuedUtc = DateTime.UtcNow.AddHours(-2);
            }

            if (folderQuery)
            {
                return Task.FromResult(Json("{\"files\":[{\"id\":\"folder\",\"name\":\"Configured\"}]}"));
            }

            var responseBody = stage == "after-completed"
                ? "{\"files\":[{\"id\":\"obsolete\",\"name\":\"obsolete.pdf\"}]}"
                : "{\"files\":[]}";
            return Task.FromResult(Json(responseBody));
        });
        using var tokens = new SdkTokens(handler, refreshToken: null);
        using var auth = new GoogleAuthentication(Path.Combine(directory, "auth"), tokens);
        using var services = new ServiceCollection().BuildServiceProvider();
        try
        {
            await auth.Login("fixture", services)
                .WithCredentials(AuthConfig)
                .Execute(default);
            credential = await auth.Resolve(
                new GoogleCredentialRequest(
                    AuthConfig,
                    GoogleAuthentication.LoginScopes,
                    "fixture",
                    services),
                default);
            if (stage == "planning")
            {
                credential.Token.IssuedUtc = DateTime.UtcNow.AddHours(-2);
            }

            using var service = CredentialService(handler, credential);
            using var provider = new GoogleDriveSyncProvider(service);
            Console.SetOut(stdout);
            Console.SetError(stderr);
            Assert.Equal(
                expected: exit,
                actual: await new DriveFixture(provider).Publish(
                    new()
                    {
                        NoCache = true,
                        DataDirectory = Path.Combine(AppContext.BaseDirectory, "fixtures"),
                    },
                    new()
                    {
                        Profile = TestProfiles.Owner,
                    },
                    new()
                    {
                        Directory = Path.Combine(directory, "output"),
                    },
                    new()
                    {
                        Json = true,
                    },
                    new()
                    {
                        Apply = stage != "planning",
                    }));
            using var json = System.Text.Json.JsonDocument.Parse(stdout.ToString());
            Assert.Equal(
                expected: exit,
                actual: json.RootElement.GetProperty("exitCode")
                    .GetInt32());
            if (stage != "planning")
            {
                var outcomes = json.RootElement.GetProperty("data")
                    .GetProperty("outcomes")
                    .EnumerateArray()
                    .ToArray();
                var failedIndex = stage == "after-completed" ? 1 : 0;
                if (failedIndex == 1)
                {
                    var firstState = outcomes[0].GetProperty("state")
                        .GetString();
                    Assert.Equal(
                        expected: "completed",
                        actual: firstState);
                }

                var failedState = outcomes[failedIndex].GetProperty("state")
                    .GetString();
                Assert.Equal(
                    expected: "failed",
                    actual: failedState);
                Assert.All(
                    outcomes.Skip(failedIndex + 1),
                    x => Assert.Equal(
                        expected: "not-attempted",
                        actual: x.GetProperty("state")
                            .GetString()));
            }
            if (exit == 4)
            {
                Assert.Contains(expectedSubstring: "auth login google", actualString: stderr.ToString());
            }

            Assert.Equal(expected: readsAndWrites, actual: handler.Requests.Count);
            Assert.Equal(expected: writes, actual: handler.Requests.Count(x => x.Method != "GET"));
            Assert.DoesNotContain(expectedSubstring: "access-secret", actualString: stdout.ToString() + stderr);
        }
        finally
        {
            Console.SetOut(original);
            Console.SetError(originalError);
            Directory.Delete(directory, true);
        }
    }

    private static BuiltGoogleCredentialsConfig AuthConfig
    {
        get
        {
            return new()
            {
                CredentialsPath = "unused",
                ApiKeysSource =
                    new ManualGoogleApiKeysSource
                    {
                        Value = new()
                        {
                            ClientId = "fixture",
                            ClientSecret = "fixture",
                        },
                    },
            };
        }
    }

    private static DriveService CredentialService(Transport handler, UserCredential credential)
    {
        return new(
            new BaseClientService.Initializer
            {
                HttpClientFactory = new Factory(handler),
                HttpClientInitializer = credential,
                ApplicationName = "fixture",
                DefaultExponentialBackOffPolicy = ExponentialBackOffPolicy.None,
            });
    }

    private sealed class SdkTokens(Transport handler, string? refreshToken = "refresh")
        : IGoogleTokenProvider, IDisposable
    {
        private readonly List<GoogleAuthorizationCodeFlow> _flows = [];

        public Task<TokenResponse> Consent(
            GoogleTokenContext context,
            CancellationToken token)
        {
            return Task.FromResult(new TokenResponse
            {
                AccessToken = "access-secret",
                RefreshToken = refreshToken,
                Scope = string.Join(' ', context.Scopes),
                IssuedUtc = DateTime.UtcNow,
                ExpiresInSeconds = 3600,
            });
        }

        public Task<TokenResponse?> Refresh(
            GoogleTokenContext context,
            TokenResponse authorization,
            CancellationToken token)
            => throw new Xunit.Sdk.XunitException("Refresh must use the production SDK after resolution.");

        public UserCredential CreateCredential(
            GoogleTokenContext context,
            TokenResponse authorization,
            IDataStore store)
        {
            var flow = new GoogleAuthorizationCodeFlow(
                new()
                {
                    ClientSecrets = context.Secrets,
                    Scopes = context.Scopes,
                    DataStore = store,
                    HttpClientFactory = new Factory(handler),
                });
            _flows.Add(flow);
            return new(
                flow,
                context.Teacher,
                authorization);
        }

        public void Dispose()
        {
            foreach (var flow in _flows)
            {
                flow.Dispose();
            }
        }
    }

    private sealed class RejectingSettings : IInitializer<ResolvedSettings>
    {
        public ValueTask<ResolvedSettings> InitializeAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The settings were loaded.");
    }

    [Theory]
    [InlineData("")]
    [InlineData("\0")]
    public async Task InvalidOutputPathFailsBeforeSettingsScheduleOrAuthentication(string path)
    {
        void RejectSettings(IServiceCollection services)
        {
            services.RemoveScopeValue<ResolvedSettings>();
            services.AddInitialized<ResolvedSettings, RejectingSettings>();
        }

        var original = Console.Out;
        using var stdout = new StringWriter();
        try
        {
            Console.SetOut(stdout);
            Assert.Equal(
                expected: 2,
                actual: await new DriveFixture(null, RejectSettings).Publish(
                    new()
                    {
                        DataDirectory = "missing-source",
                    },
                    new(),
                    new()
                    {
                        Directory = path,
                    },
                    new()
                    {
                        Json = true,
                    },
                    new()));
            using var json = System.Text.Json.JsonDocument.Parse(stdout.ToString());
            Assert.Equal(
                expected: 2,
                actual: json.RootElement.GetProperty("exitCode")
                    .GetInt32());
            Assert.Empty(json.RootElement.GetProperty("outputs")
                .EnumerateArray());
        }
        finally
        {
            Console.SetOut(original);
        }
    }

    private static DriveService Service(Transport handler)
    {
        return new(
            new BaseClientService.Initializer
            {
                HttpClientFactory = new Factory(handler),
                ApplicationName = "fixture",
            });
    }

    private static HttpResponseMessage Json(string json)
    {
        return new(HttpStatusCode.OK)
        {
            Content = new StringContent(
                json,
                Encoding.UTF8,
                "application/json"),
        };
    }

    private sealed class Factory(Transport handler) : HttpClientFactory
    {
        protected override HttpMessageHandler CreateHandler(CreateHttpClientArgs args) => handler;
    }

    private sealed class Transport(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
        : HttpMessageHandler
    {
        public List<DriveRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests.Add(new(
                Method: request.Method.Method,
                Uri: request.RequestUri!.ToString(),
                Body: request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken)));
            return await respond(request, cancellationToken);
        }
    }
}
