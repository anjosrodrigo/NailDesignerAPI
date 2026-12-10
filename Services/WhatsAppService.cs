using System.Text.Json;
using System.Text;

namespace NailDesignerAPI.Services {
    public class WhatsAppService {

        private readonly HttpClient _httpClient;
        private readonly IConfiguration _configuration;
        private readonly ILogger<WhatsAppService> _logger;

        public WhatsAppService( HttpClient httpClient, IConfiguration configuration, ILogger<WhatsAppService> logger ) {
            _httpClient = httpClient;
            _configuration = configuration;
            _logger = logger;
        }

        public async Task<bool> SendMessageAsync( string phone, string message ) {

            // Mask the phone number for logging purposes (personal data, LGPD)
            var masked = phone.Length > 4 ? $"***{phone[ ^4.. ]}" : "***";

            try {
                var instance = _configuration[ "WhatsApp:Instance" ];
                var apikey = _configuration[ "WhatsApp:ApiKey" ];
                var baseUrl = _configuration[ "WhatsApp:BaseUrl" ];

                _httpClient.DefaultRequestHeaders.Clear();
                _httpClient.DefaultRequestHeaders.Add( "apikey", apikey );

                var json = JsonSerializer.Serialize( new { number = phone, text = message } );

                var content = new StringContent( json, Encoding.UTF8, "application/json" );

                var response = await _httpClient.PostAsync(
                    $"{baseUrl}/message/sendText/{instance}",
                    content
                );

                if( !response.IsSuccessStatusCode ) {
                    var body = await response.Content.ReadAsStringAsync();
                    _logger.LogError( "WhatsApp send failed for {Phone}. Status {Status}: {Body}",
                        masked, (int)response.StatusCode, body );
                    return false;
                }

                return true;
            }
            catch( Exception ex ) {
                _logger.LogError( ex, "WhatsApp send threw an exception for {Phone}", masked );
                return false;
            }
        }

        public async Task<bool> SendAppointmentConfirmationAsync( string phone, string clientName, DateTime startTime, string serviceName ) {

            var message = $"Olá {clientName}! 😊 \n" +
                          $"Seu agendamento foi confirmado!\n\n" +
                          $"📅 Data: {startTime:dd/MM/yyyy}\n" +
                          $"⏰ Horário: {startTime:HH:mm}\n" +
                          $"💅 Serviço: {serviceName}\n\n" +
                          $"Aguardamos você!";

            return await SendMessageAsync( phone, message );
        }

        public async Task<bool> SendAppointmentReminderAsync( string phone, string clientName, DateTime startTime, string serviceName ) {

            var message = $"Olá {clientName}! 😊\n" +
                          $"Lembrando seu agendamento amanhã:\n\n" +
                          $"⏰ Horário: {startTime:HH:mm}\n" +
                          $"💅 Serviço: {serviceName} \n\n" +
                          $"Por gentileza, confirme sua presença respondendo SIM ou NÃO.\n" +
                          $"Caso não confirme, seu agendamento será cancelado automaticamente.";

            return await SendMessageAsync( phone, message );
        }

        public async Task<bool> SendAppointmentRescheduledAsync( string phone, string clientName, DateTime oldStart, DateTime newStart, string serviceName ) {

            var message = $"Olá {clientName}! 😊\n" +
                          $"Seu agendamento foi alterado.\n\n" +
                          $"De: {oldStart:dd/MM/yyyy} às {oldStart:HH:mm}\n" +
                          $"Para: {newStart:dd/MM/yyyy} às {newStart:HH:mm}\n" +
                          $"💅 Serviço: {serviceName}\n\n" +
                          $"Qualquer dúvida, é só responder esta mensagem.";

            return await SendMessageAsync( phone, message );
        }

        public async Task<bool> SendAppointmentCancelledAsync( string phone, string clientName, DateTime startTime, string serviceName ) {

            var message = $"Olá {clientName}!\n" +
                          $"Seu agendamento foi cancelado:\n\n" +
                          $"📅 Data: {startTime:dd/MM/yyyy}\n" +
                          $"⏰ Horário: {startTime:HH:mm}\n" +
                          $"💅 Serviço: {serviceName}\n\n" +
                          $"Se quiser remarcar, é só responder esta mensagem.";

            return await SendMessageAsync( phone, message );
        }

        public async Task<bool> SendBirthdayMessageAsync( string phone, string clientName ) {

            var message = $"🎉 Feliz Aniversário, {clientName}! 🎂\n\n" +
                          $"Que seu dia seja incrível!\n\n" +
                          $"Com carinho, sua Nail Designer 💅";

            return await SendMessageAsync( phone, message );
        }
    }
}
