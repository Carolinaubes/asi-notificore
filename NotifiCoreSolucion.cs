using System;
using System.Collections.Generic;

namespace NotifiCore
{
    // 1. MODELOS DE DOMINIO
    public class Evento
    {
        public string Tipo { get; set; } // "RETRASO_MENOR", "RETRASO_CRITICO", "ENTREGA_FALLIDA"
    }

    public class Destinatario
    {
        public string Rol { get; set; } // "CLIENTE", "REPARTIDOR", "SOPORTE"
        public string Telefono { get; set; }
        public string Email { get; set; }
        public string DeviceId { get; set; }

        // Regla técnica del dominio: saber si cuenta con dispositivo para push
        public bool TieneDispositivo() => !string.IsNullOrWhiteSpace(DeviceId);
    }

    // 2. APIS / SDKs EXTERNOS: Simula proveedores
    public class SmsThirdPartyService
    {
        public void SendRawSms(string phoneNumber, string text) =>
            Console.WriteLine($"[SMS Gateway] Enviado a {phoneNumber}: \"{text}\"");
    }

    public class EmailThirdPartyService
    {
        public void SendStructuredEmail(string emailAddress, string subject, string body) =>
            Console.WriteLine($"[Email Gateway] Enviado a {emailAddress} | Asunto: {subject} | Cuerpo: \"{body}\"");
    }

    public class PushThirdPartyService
    {
        public void SendPushNotification(string deviceToken, string payload) =>
            Console.WriteLine($"[Push Gateway] Push enviado al DeviceId {deviceToken}: \"{payload}\"");
    }

    // 3. PATRÓN ADAPTER: Unifica la forma de comunicarse con los proveedores
    public interface IProveedorCanal
    {
        void Enviar(Destinatario destinatario, string mensaje);
    }

    public class SmsAdapter : IProveedorCanal
    {
        private readonly SmsThirdPartyService _smsService = new();

        public void Enviar(Destinatario destinatario, string mensaje)
        {
            _smsService.SendRawSms(destinatario.Telefono, mensaje);
        }
    }

    public class EmailAdapter : IProveedorCanal
    {
        private readonly EmailThirdPartyService _emailService = new();

        public void Enviar(Destinatario destinatario, string mensaje)
        {
            _emailService.SendStructuredEmail(destinatario.Email, "Actualización NotifiCore", mensaje);
        }
    }

    public class PushAdapter : IProveedorCanal
    {
        private readonly PushThirdPartyService _pushService = new();

        public void Enviar(Destinatario destinatario, string mensaje)
        {
            // El Adapter solo se encarga de la traducción técnica hacia la API externa
            _pushService.SendPushNotification(destinatario.DeviceId, mensaje);
        }
    }

    // 4. POLÍTICAS DE NOTIFICACIÓN: Encapsulan la regla de negocio para cada caso
    public interface IPoliticaNotificacion
    {
        string ObtenerMensaje();
        IProveedorCanal ObtenerCanal(Destinatario destinatario);
    }

    // Política 1: Retraso Menor para Cliente -> SMS
    public class PoliticaRetrasoMenorCliente : IPoliticaNotificacion
    {
        public string ObtenerMensaje() => "Tu pedido tiene un retraso menor.";
        public IProveedorCanal ObtenerCanal(Destinatario destinatario) => new SmsAdapter();
    }

    // Política 2: Retraso Menor para Otros (Soporte/Repartidor) -> Email
    public class PoliticaRetrasoMenorGeneral : IPoliticaNotificacion
    {
        public string ObtenerMensaje() => "Retraso menor reportado.";
        public IProveedorCanal ObtenerCanal(Destinatario destinatario) => new EmailAdapter();
    }

    // Política 3: Retraso Crítico para Repartidor -> Push preferido, Fallback Email si no hay DeviceId
    public class PoliticaRetrasoCriticoRepartidor : IPoliticaNotificacion
    {
        public string ObtenerMensaje() => "Reasignación posible por retraso crítico.";

        public IProveedorCanal ObtenerCanal(Destinatario destinatario)
        {
            // Control de LSP: La política decide el canal alternativo sin alterar el contrato del PushAdapter
            if (destinatario.TieneDispositivo())
            {
                return new PushAdapter();
            }
            return new EmailAdapter(); // Fallback explícito
        }
    }

    // Política 4: Retraso Crítico para Cliente -> SMS
    public class PoliticaRetrasoCriticoCliente : IPoliticaNotificacion
    {
        public string ObtenerMensaje() => "Retraso crítico en tu pedido.";
        public IProveedorCanal ObtenerCanal(Destinatario destinatario) => new SmsAdapter();
    }

    // Política 5: Entrega Fallida para Cliente -> SMS
    public class PoliticaEntregaFallidaCliente : IPoliticaNotificacion
    {
        public string ObtenerMensaje() => "Tu entrega no pudo completarse.";
        public IProveedorCanal ObtenerCanal(Destinatario destinatario) => new SmsAdapter();
    }

    // 5. PATRÓN REGISTRY: Diccionario dinámico de reglas
    public class PoliticaRegistry
    {
        // Clave: Tupla (TipoEvento, Rol) -> Valor: Función constructora de la política
        private readonly Dictionary<(string Evento, string Rol), Func<IPoliticaNotificacion>> _reglas = new();

        public void Registrar(string tipoEvento, string rol, Func<IPoliticaNotificacion> creadorPolitica)
        {
            var key = (tipoEvento.ToUpper(), rol.ToUpper());
            _reglas[key] = creadorPolitica;
        }

        public IPoliticaNotificacion ObtenerPolitica(string tipoEvento, string rol)
        {
            var key = (tipoEvento.ToUpper(), rol.ToUpper());

            if (_reglas.TryGetValue(key, out var creador))
            {
                // Se ejecuta el delegado () => new PoliticaX() y se retorna la instancia
                return creador();
            }

            throw new InvalidOperationException($"[Registry Error] No hay regla registrada para: Evento={tipoEvento}, Rol={rol}");
        }
    }

    // 6. SERVICIO PRINCIPAL (NotificacionService - Cumple SRP y OCP)
    public class NotificacionService
    {
        private readonly PoliticaRegistry _registry;

        // Inyección del Registry (desacoplado de la creación estática)
        public NotificacionService(PoliticaRegistry registry)
        {
            _registry = registry;
        }

        public void Notificar(Evento evento, Destinatario destinatario)
        {
            // Consulta al Registry cuál es la política para este evento y rol
            IPoliticaNotificacion politica = _registry.ObtenerPolitica(evento.Tipo, destinatario.Rol);

            // La política entrega el mensaje y determina el canal (incluyendo fallbacks)
            string mensaje = politica.ObtenerMensaje();
            IProveedorCanal canal = politica.ObtenerCanal(destinatario);

            // El Adapter seleccionado traduce y ejecuta el envío
            canal.Enviar(destinatario, mensaje);
        }
    }

    // =========================================================================
    // 7. EJECUCIÓN Y DEMOSTRACIÓN (Program.cs)
    // =========================================================================
    public class Program
    {
        public static void Main()
        {
            // Aquí se registran todas las reglas conocidas sin tocar el código interno del servicio.
            var registry = new PoliticaRegistry();

            registry.Registrar("RETRASO_MENOR", "CLIENTE", () => new PoliticaRetrasoMenorCliente());
            registry.Registrar("RETRASO_MENOR", "SOPORTE", () => new PoliticaRetrasoMenorGeneral());
            registry.Registrar("RETRASO_CRITICO", "CLIENTE", () => new PoliticaRetrasoCriticoCliente());
            registry.Registrar("RETRASO_CRITICO", "REPARTIDOR", () => new PoliticaRetrasoCriticoRepartidor());
            registry.Registrar("ENTREGA_FALLIDA", "CLIENTE", () => new PoliticaEntregaFallidaCliente());

            // --- PASO B: CREACIÓN DEL SERVICIO ---
            var notificacionService = new NotificacionService(registry);

            // --- CASO 1: Repartidor con DeviceId -> Recibe PUSH ---
            Console.WriteLine("--- CASO 1: Repartidor CON DeviceId ---");
            var repartidorConPush = new Destinatario
            {
                Rol = "REPARTIDOR",
                Email = "repartidor@logistica.com",
                DeviceId = "DEVICE_TOKEN_ABC123"
            };
            notificacionService.Notificar(new Evento { Tipo = "RETRASO_CRITICO" }, repartidorConPush);

            // --- CASO 2: Repartidor sin DeviceId -> Recibe EMAIL (Fallback) ---
            Console.WriteLine("\n--- CASO 2: Repartidor SIN DeviceId (Fallback) ---");
            var repartidorSinPush = new Destinatario
            {
                Rol = "REPARTIDOR",
                Email = "repartidor@logistica.com",
                DeviceId = null
            };
            notificacionService.Notificar(new Evento { Tipo = "RETRASO_CRITICO" }, repartidorSinPush);

            // --- CASO 3: Cliente con Retraso Menor -> Recibe SMS ---
            Console.WriteLine("\n--- CASO 3: Cliente Retraso Menor ---");
            var cliente = new Destinatario
            {
                Rol = "CLIENTE",
                Telefono = "+57 310 9876543"
            };
            notificacionService.Notificar(new Evento { Tipo = "RETRASO_MENOR" }, cliente);
        }
    }
}