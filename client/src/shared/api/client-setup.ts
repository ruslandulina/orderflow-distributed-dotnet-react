import { client } from './generated/client.gen';

// Configure base URL from environment variables
client.setConfig({
  baseUrl: import.meta.env.VITE_API_BASE_URL ?? 'http://localhost:5054',
});

// Global error interceptor (e.g., logging RFC 7807 ProblemDetails or handling 401)
client.interceptors.error.use((error) => {
  console.error('[API Error]:', error);
  return error;
}); 