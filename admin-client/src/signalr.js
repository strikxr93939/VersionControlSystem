import * as signalR from '@microsoft/signalr';

// Тот же базовый URL что и у api.js
const API_BASE = process.env.REACT_APP_API_URL || 'http://localhost:5186';

let connection = null;

export function getConnection() {
  if (!connection) {
    connection = new signalR.HubConnectionBuilder()
      .withUrl(`${API_BASE}/hubs/monitoring`, {
        // Разрешаем все транспорты — SignalR сам выберет лучший доступный.
        // WebSockets → Server-Sent Events → Long Polling (fallback).
        // Если в будущем появится прокси, блокирующий WS — SSE/LP подхватят.
        transport:
          signalR.HttpTransportType.WebSockets |
          signalR.HttpTransportType.ServerSentEvents |
          signalR.HttpTransportType.LongPolling,
      })
      .withAutomaticReconnect([0, 2000, 5000, 10000, 30000])
      .configureLogging(signalR.LogLevel.Warning)
      .build();
  }
  return connection;
}

export { API_BASE };
