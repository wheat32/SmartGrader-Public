using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Mysqlx.Datatypes;

namespace SmartGrader.Utils
{
    public class AIArbitrator
    {
        private class Message
        {
            [JsonPropertyName("role")]
            public string Role { get; set; } = "user";

            [JsonPropertyName("content")]
            public string Content { get; set; } = string.Empty;
        }

        private class ChatRequestBody
        {
            [JsonPropertyName("model")]
            public string Model { get; set; } = "deepseek-r1-distill-qwen-14b";

            [JsonPropertyName("messages")]
            public List<Message> Messages { get; set; } = [];

            [JsonPropertyName("max_tokens")]
            public int MaxTokens { get; set; } = 8192;

            [JsonPropertyName("temperature")]
            public double Temperature { get; set; } = 0.7;
        }

        private const String APIUrl = "http://localhost:1234/v1/chat/completions"; // Local LLM endpoint
        private readonly IHttpClientFactory HttpClientFactory;

        public AIArbitrator(IHttpClientFactory httpClientFactory)
        {
            HttpClientFactory = httpClientFactory;
        }

        public async Task<String?> MakeRequest(String prompt, String? systemPrompt = null)
        {
            ChatRequestBody body = new ChatRequestBody
            {
                Messages =
                [
                    new Message { Role = "system", Content = systemPrompt ?? String.Empty },
                    new Message { Role = "user", Content = prompt }
                ]
            };

            String jsonRequest = JsonSerializer.Serialize(body);

            using HttpClient client = HttpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromMinutes(5);

            try
            {
                StringContent content = new StringContent(jsonRequest, Encoding.UTF8, "application/json");
                HttpResponseMessage httpResponse = await client.PostAsync(APIUrl, content);
                
                // Check if the request was successful
                if (httpResponse.IsSuccessStatusCode 
                    && httpResponse.StatusCode != HttpStatusCode.NoContent)
                {
                    // Read the response content
                    String responseContent = await httpResponse.Content.ReadAsStringAsync();

                    using JsonDocument document = JsonDocument.Parse(responseContent);

                    // Output the response
                    return document.RootElement
                        .GetProperty("choices")[0]
                        .GetProperty("message")
                        .GetProperty("content")
                        .GetString();
                }
                else
                {
                    // Output error message
                    Console.WriteLine($"Error: {httpResponse.StatusCode}");
                    return null;
                }
            }
            catch (Exception ex)
            {
                // Output any exception
                Console.Error.WriteLine($"Exception: {ex.Message}");
                return null;
            }
        }
    }
}
