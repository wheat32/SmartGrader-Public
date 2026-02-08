using Renci.SshNet;
using System.Text.Json;

namespace SmartGrader.Utils
{
    public static class SSHHelper
    {
        public static String Host { get; private set; } = String.Empty;
        public static int Port { get; private set; } = 22;
        public static String Username { get; private set; } = String.Empty;
        public static String Password { get; private set; } = String.Empty;

        private static readonly Object _ExecuteRemoteCommandLock = new Object();

        static SSHHelper()
        {
            String jsonString = File.ReadAllText("SSH_Credentials.json");
            var jsonObject = JsonSerializer.Deserialize<Dictionary<String, String>>(jsonString);
            Host = jsonObject!["host"];
            Port = Int32.Parse(jsonObject!["port"]);
            Username = jsonObject!["username"];
            Password = jsonObject!["password"];
        }

        public static bool ExecuteRemoteCommand(String command)
        {
            lock (_ExecuteRemoteCommandLock)
            {
                bool success = true;

                using (SshClient client = new SshClient(Host, Port, Username, Password))
                {
                    try
                    {
                        client.Connect();
                        if (client.IsConnected)
                        {
                            SshCommand cmd = client.CreateCommand(command);
                            String result = cmd.Execute();
                            if(String.IsNullOrWhiteSpace(result) == false)
                            {
                                Console.WriteLine(result);
                            }
                            
                            if(String.IsNullOrWhiteSpace(cmd.Error) == false)
                            {
                                Console.Error.WriteLine($"Error: {cmd.Error}");
                            }
                        }
                        else
                        {
                            Console.WriteLine("SSH connection failed.");
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"Exception: {ex.Message}");
                        success = false;
                    }
                    finally
                    {
                        if (client.IsConnected)
                        {
                            client.Disconnect();
                        }
                    }

                    return success;
                }
            }
        }
    }
}
