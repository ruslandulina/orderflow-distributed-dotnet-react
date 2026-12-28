import assert from 'node:assert/strict';
import { after, before, test } from 'node:test';
import { HubConnectionBuilder } from '@microsoft/signalr';
import { createServer } from 'vite';

let server;
let service;

before(async () => {
  server = await createServer({
    appType: 'custom',
    logLevel: 'silent',
    server: { middlewareMode: true },
  });
  ({ orderSignalRService: service } = await server.ssrLoadModule('/src/shared/api/order-signalr.ts'));
});

after(async () => {
  await service?.stop();
  await server?.close();
});

test('retries failed connections and refreshes orders after reconnecting', async (t) => {
  t.mock.timers.enable({ apis: ['setTimeout'] });
  t.mock.method(console, 'info', () => {});
  t.mock.method(console, 'error', () => {});
  t.mock.method(console, 'warn', () => {});

  let onUpdate;
  let onReconnected;
  let onClose;
  let startCount = 0;
  const connection = {
    on: (_name, callback) => { onUpdate = callback; },
    onreconnected: (callback) => { onReconnected = callback; },
    onclose: (callback) => { onClose = callback; },
    start: async () => {
      startCount++;
      if (startCount === 1) throw new Error('API unavailable');
    },
    stop: async () => { onClose(); },
  };
  t.mock.method(HubConnectionBuilder.prototype, 'build', () => connection);

  let invalidations = 0;
  let allInvalidations = 0;
  const queryClient = {
    invalidateQueries: (options) => {
      if (options) {
        assert.equal(options.predicate({ queryKey: [{ _id: 'getApiV1Orders', _infinite: true }] }), true);
        assert.equal(options.predicate({ queryKey: [{ _id: 'otherQuery' }] }), false);
      } else {
        allInvalidations++;
      }
      invalidations++;
      return Promise.resolve();
    },
  };

  service.start(queryClient);
  await Promise.resolve();
  assert.equal(startCount, 1);
  assert.equal(invalidations, 0);

  t.mock.timers.tick(5000);
  await Promise.resolve();
  assert.equal(startCount, 2);
  assert.equal(invalidations, 1);

  onUpdate({ orderId: 'order-1', status: 1 });
  onReconnected();
  assert.equal(invalidations, 3);
  assert.equal(allInvalidations, 1);

  onClose(new Error('Reconnect attempts exhausted'));
  t.mock.timers.tick(5000);
  await Promise.resolve();
  assert.equal(startCount, 3);
  assert.equal(invalidations, 4);

  onClose(new Error('Reconnect attempts exhausted'));
  await service.stop();
  t.mock.timers.tick(5000);
  assert.equal(startCount, 3);
});
