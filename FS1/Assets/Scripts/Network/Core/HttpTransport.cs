using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Serialization;
using UnityEngine;
using UnityEngine.Networking;
using FS1.Network.Errors;

namespace FS1.Network.Core
{
    /// <summary>
    /// Result of an HTTP request.
    /// </summary>
    public sealed class NetworkResponse<T>
    {
        public bool IsSuccess { get; set; }
        public int StatusCode { get; set; }
        public T Data { get; set; }
        public Error ErrorData { get; set; }

        public bool IsSessionExpired => StatusCode == 401;
    }

    /// <summary>
    /// Low-level HTTP communication layer using UnityWebRequest.
    /// All requests use POST with JSON bodies serialized via Newtonsoft.Json.
    /// </summary>
    public static class HttpTransport
    {
        private static readonly JsonSerializerSettings SerializerSettings = new JsonSerializerSettings
        {
            ContractResolver = new DefaultContractResolver(),
            Converters = { new StringEnumConverter(), new IdJsonConverter() },
        };

        /// <summary>
        /// Sends a POST request and deserializes the response body.
        /// Must be called from the Unity main thread.
        /// </summary>
        public static async UniTask<NetworkResponse<TResp>> PostAsync<TReq, TResp>(
            string url,
            TReq request,
            Dictionary<string, string> headers = null,
            int timeoutSec = 0)
        {
            string requestBody = JsonConvert.SerializeObject(request, SerializerSettings);
            byte[] bodyBytes = Encoding.UTF8.GetBytes(requestBody);

            string route = ExtractRoute(url);
#if UNITY_EDITOR
            if (route != "ping")
            {
                Debug.Log($"[HttpTransport] Tx {route} body {requestBody}");
            }
#endif

            using UnityWebRequest webRequest = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST);
            webRequest.uploadHandler = new UploadHandlerRaw(bodyBytes);
            webRequest.downloadHandler = new DownloadHandlerBuffer();
            webRequest.SetRequestHeader("Content-Type", "application/json");

            // timeoutSec > 0 이면 UnityWebRequest 자체 타임아웃(초)을 건다. 기본 0 =
            // 무제한 — 기존 모든 caller, 특히 pushd long-poll fetch(서버가 이벤트까지
            // 커넥션을 hold-open 하는 설계)의 동작을 그대로 보존한다. opt-in 한 호출
            // (gatewayd /endpoint/status 같은 짧은 pre-login 요청) 만 bound 를 갖는다.
            // 초과 시 UnityWebRequest 는 ConnectionError + responseCode 0 으로 끝나
            // 아래 분기에서 IsSuccess=false 가 되므로 caller 가 정상 fallback 한다.
            if (timeoutSec > 0)
            {
                webRequest.timeout = timeoutSec;
            }

            if (headers != null)
            {
                foreach (KeyValuePair<string, string> header in headers)
                {
                    webRequest.SetRequestHeader(header.Key, header.Value);
                }
            }

            await SendWebRequestAsync(webRequest);

            int statusCode = (int)webRequest.responseCode;
            string responseText = webRequest.downloadHandler != null
                ? webRequest.downloadHandler.text
                : string.Empty;
#if UNITY_EDITOR
            if (route != "ping")
            {
                Debug.Log($"[HttpTransport] Rx {route} ({statusCode}) body {responseText}");
            }
#endif

            if (statusCode == 200)
            {
                TResp data = JsonConvert.DeserializeObject<TResp>(
                    responseText,
                    SerializerSettings);
                return new NetworkResponse<TResp>
                {
                    IsSuccess = true,
                    StatusCode = statusCode,
                    Data = data,
                };
            }

            if (statusCode == 401)
            {
                return new NetworkResponse<TResp>
                {
                    IsSuccess = false,
                    StatusCode = statusCode,
                    ErrorData = new Error
                    {
                        Info = new Proto
                        {
                            Code = EErrorCode.InvalidAccessToken,
                            Handle = EErrorHandle.Close,
                            Dev = "Session expired (401 Unauthorized).",
                        },
                    },
                };
            }

            if (statusCode >= 400 && statusCode < 500)
            {
                Error errorData = TryParseError(responseText);
                return new NetworkResponse<TResp>
                {
                    IsSuccess = false,
                    StatusCode = statusCode,
                    ErrorData = errorData,
                };
            }

            // 5xx or unexpected codes treated as server error.
            return new NetworkResponse<TResp>
            {
                IsSuccess = false,
                StatusCode = statusCode,
                ErrorData = new Error
                {
                    Info = new Proto
                    {
                        Code = EErrorCode.General,
                        Handle = EErrorHandle.Close,
                        Dev = $"Server error: HTTP {statusCode}.",
                    },
                },
            };
        }

        // Trim scheme + host + leading "/secure/" so the diagnostic log shows
        // a short route like "fleet/target" rather than the full URL. Keeps
        // logs readable when the server address changes (localhost vs prod).
        private static string ExtractRoute(string url)
        {
            if (string.IsNullOrEmpty(url))
            {
                return url;
            }
            int schemeEnd = url.IndexOf("://", StringComparison.Ordinal);
            int pathStart = schemeEnd < 0 ? 0 : url.IndexOf('/', schemeEnd + 3);
            if (pathStart < 0)
            {
                return url;
            }
            string path = url.Substring(pathStart);
            const string SecurePrefix = "/secure/";
            if (path.StartsWith(SecurePrefix, StringComparison.Ordinal))
            {
                return path.Substring(SecurePrefix.Length);
            }
            return path.TrimStart('/');
        }

        private static UniTask SendWebRequestAsync(UnityWebRequest webRequest)
        {
            var tcs = new UniTaskCompletionSource<bool>();
            AsyncOperation operation = webRequest.SendWebRequest();
            operation.completed += _ => tcs.TrySetResult(true);
            return tcs.Task;
        }

        private static Error TryParseError(string responseText)
        {
            if (string.IsNullOrEmpty(responseText))
            {
                return new Error
                {
                    Info = new Proto
                    {
                        Code = EErrorCode.General,
                        Handle = EErrorHandle.Close,
                        Dev = "Empty error response body.",
                    },
                };
            }

            try
            {
                return JsonConvert.DeserializeObject<Error>(responseText, SerializerSettings);
            }
            catch (Exception ex)
            {
                return new Error
                {
                    Info = new Proto
                    {
                        Code = EErrorCode.General,
                        Handle = EErrorHandle.Close,
                        Dev = $"Failed to parse error response: {ex.Message}.",
                    },
                };
            }
        }
    }
}
