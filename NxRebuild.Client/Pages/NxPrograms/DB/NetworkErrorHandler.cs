// Copyright (c) 2026 Akino n-hatanaka
// Licensed under the Nexus Transformation License 1.0.
// See LICENSE file in the project root for full license information.

using NxRebuild.shared;
using System.Net;
using System.Net.Http.Json;
namespace NxRebuild.Client.Pages.NxPrograms.DB {
    public static class NxHttpClientFactory {
        public static HttpClient Create() {
            // 1. ハンドラをインスタンス化
            var errorHandler = new NetworkErrorHandler();

            // 2. その裏側に通常の通信ハンドラをぶら下げる
            errorHandler.InnerHandler = new HttpClientHandler();

            // 3. エラーハンドラをラップした HttpClient を生成して返す
            return new HttpClient(errorHandler);
        }
    }

    public static class NxHttpExtensions {
        public static async Task<NxOperationResult<TKey>> PostForResultAsync<TKey, TBody>(
                this HttpClient http, string url, TBody body) {
            var response = await http.PostAsJsonAsync(url, body);

            if (!response.IsSuccessStatusCode) {
                if (response.StatusCode == HttpStatusCode.ServiceUnavailable)
                    return new() { OperationErrorCode = NxOperationErrorCode.HttpError, Message = "サーバーへ接続できません" };
                try {
                    var err = await response.Content.ReadFromJsonAsync<NxOperationResult<TKey>>();
                    if (err != null && !err.Success) return err;
                } catch { }
                return new() { OperationErrorCode = NxOperationErrorCode.HttpError, Message = $"HTTPエラー: {response.StatusCode}" };
            }
            try {
                return await response.Content.ReadFromJsonAsync<NxOperationResult<TKey>>()
                       ?? new() { OperationErrorCode = NxOperationErrorCode.Unknown, Message = "結果が返されませんでした" };
            } catch (Exception ex) {
                return new() { OperationErrorCode = NxOperationErrorCode.ResponseParseError, Message = $"レスポンス解析エラー: {ex.Message}" };
            }
        }
    }

    public sealed class NetworkErrorHandler : DelegatingHandler {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) {
            const int retryCount = 1;
            Console.WriteLine("NetworkErrorHandler");
            for (int retry = 0; ; retry++) {
                try {
                    return await base.SendAsync(request, cancellationToken);
                } catch (HttpRequestException ex) {
                    // GETだけ1回リトライ
                    if (request.Method == HttpMethod.Get && retry < retryCount) {
                        await Task.Delay(500, cancellationToken);
                        continue;
                    }

                    return NetworkDown(ex);
                } catch (TaskCanceledException ex)
                      when (!cancellationToken.IsCancellationRequested) {
                    // Timeout

                    if (request.Method == HttpMethod.Get && retry < retryCount) {
                        await Task.Delay(500, cancellationToken);
                        continue;
                    }

                    return NetworkDown(ex);
                }
            }
        }

        private static HttpResponseMessage NetworkDown(Exception ex)
            => new(HttpStatusCode.ServiceUnavailable) {
                ReasonPhrase = $"Network error: {ex.Message}"
            };
    }

}
