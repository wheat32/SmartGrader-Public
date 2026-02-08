using Microsoft.AspNetCore.Components;
using SmartGrader.Utils;

namespace SmartGrader.Components.Pages.SQLGrader
{
    public partial class ConnectionSetup : ComponentBase
    {
        private String ConnectionIpAddress { get; set; } = "127.0.0.1";
        private int ConnectionPort { get; set; } = 3306;
        private String ConnectionUsername { get; set; } = "root";
        private String ConnectionPassword { get; set; } = String.Empty;
        private bool ConnectionMade { get; set; } = false;
        private bool Connecting { get; set; } = false;
        private String ConnectionError { get; set; } = String.Empty;
        private bool LockConnectionFields => ConnectionMade || Connecting;

        [Parameter]
        public DatabaseHelper? DbHelper { get; set; }

        [Parameter]
        public EventCallback<DatabaseHelper> DbHelperChanged { get; set; }

        [Parameter]
        public EventCallback DisconnectClicked { get; set; }

        private async Task Connect()
        {
            if (LockConnectionFields) return;
            
            Connecting = true;
            ConnectionError = String.Empty;
            StateHasChanged();

            DbHelper = new DatabaseHelper(ConnectionIpAddress, ConnectionPort, ConnectionUsername, ConnectionPassword);
            Console.WriteLine(DbHelper.ConnectionString);
            await Task.Run(() =>
            {
                if (DbHelper.TestConnection(out String? errorText))
                {
                    ConnectionMade = true;
                    Connecting = false;
                    InvokeAsync(async () =>
                    {
                        await DbHelperChanged.InvokeAsync(DbHelper);
                    });
                }
                else
                {
                    Disconnect();
                    ConnectionError = errorText!;
                }
                InvokeAsync(StateHasChanged);
            });
        }

        private async void Disconnect()
        {
            ConnectionMade = false;
            Connecting = false;
            ConnectionPassword = String.Empty;
            ConnectionError = String.Empty;
            DbHelper = null;
            await InvokeAsync(async () =>
            {
                await DbHelperChanged.InvokeAsync(null);
                await DisconnectClicked.InvokeAsync();
            });
        }
    }
}
