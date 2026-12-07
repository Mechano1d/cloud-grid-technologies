import http from 'k6/http';
import { check } from 'k6';
import { Trend, Rate, Counter } from 'k6/metrics';

const BASE_URL = __ENV.BASE_URL || 'http://localhost:8080';
const POOL_SIZE = parseInt(__ENV.POOL_SIZE || '16', 10);
const RATE = parseInt(__ENV.RATE || '20', 10); // iterations per second

const transferLatency = new Trend('transfer_latency_ms', true);
const replayLatency = new Trend('idempotency_replay_ms', true);
const readLatency = new Trend('read_latency_ms', true);
const workflowErrors = new Rate('workflow_errors');
const idempotentReplays = new Counter('idempotent_replays_verified');

export const options = {
  scenarios: {
    identical_load: {
      executor: 'constant-arrival-rate',
      rate: RATE,
      timeUnit: '1s',
      duration: '60s',
      preAllocatedVUs: 30,
      maxVUs: 80,
    },
  },
  thresholds: {
    workflow_errors: ['rate<0.05'],
    http_req_duration: ['p(95)<1000'],
  },
};

function extractToken(res) {
  try {
    const b = res.json();
    return b.accessToken || b.token || (b.data && b.data.accessToken) || '';
  } catch (_) {
    return '';
  }
}

function login(email, password) {
  const res = http.post(
    `${BASE_URL}/api/v1/auth/login`,
    JSON.stringify({ email, password }),
    { headers: { 'Content-Type': 'application/json' } }
  );
  return res.status === 200 ? extractToken(res) : '';
}

function registerOrLogin(index, runId) {
  const email = `loadtest.${runId}.${index}@onlinebanking.local`;
  const password = 'Client#2026!';

  const regRes = http.post(
    `${BASE_URL}/api/v1/auth/register`,
    JSON.stringify({
      email,
      password,
      fullName: `Load User ${index}`,
      firstName: 'Load',
      lastName: `User${index}`,
    }),
    { headers: { 'Content-Type': 'application/json' } }
  );

  let token = regRes.status >= 200 && regRes.status < 300 ? extractToken(regRes) : '';
  if (!token) {
    token = login(email, password);
  }
  return token;
}

function ensureAccount(token) {
  const headers = {
    Authorization: `Bearer ${token}`,
    'Content-Type': 'application/json',
  };

  let res = http.get(`${BASE_URL}/api/v1/accounts`, { headers });
  let list = [];
  if (res.status === 200) {
    const b = res.json();
    list = Array.isArray(b) ? b : b.items || b.data || [];
  }

  if (list.length === 0) {
    const createRes = http.post(
      `${BASE_URL}/api/v1/accounts`,
      JSON.stringify({ currency: 'UAH', initialBalance: 10000 }),
      { headers }
    );
    if (createRes.status >= 200 && createRes.status < 300) {
      res = http.get(`${BASE_URL}/api/v1/accounts`, { headers });
      const b = res.json();
      list = Array.isArray(b) ? b : b.items || b.data || [];
    }
  }

  if (list.length === 0) return null;
  const acc = list[0];
  return {
    id: acc.id || acc.accountId,
    iban: acc.iban || acc.accountNumber || '',
  };
}

export function setup() {
  const runId = Date.now();
  const users = [];

  for (let i = 0; i < POOL_SIZE; i++) {
    const token = registerOrLogin(i, runId);
    if (!token) break;
    const account = ensureAccount(token);
    if (account && account.id) {
      users.push({ token, account });
    }
  }

  // Fallback to seeded demo users if self-registration is disabled
  if (users.length < 2) {
    for (const email of ['alice@onlinebanking.local', 'bob@onlinebanking.local']) {
      const token = login(email, 'Client#2026!');
      if (token) {
        const account = ensureAccount(token);
        if (account && account.id) users.push({ token, account });
      }
    }
  }

  if (users.length < 2) {
    throw new Error('Setup failed: need at least 2 active accounts. Check /api/v1/auth/register or enable Database__SeedOnStartup=true.');
  }

  return { users };
}

export default function (data) {
  const pool = data.users;
  const senderIdx = __ITER % pool.length;
  const receiverIdx = (senderIdx + 1) % pool.length;

  const sender = pool[senderIdx];
  const receiver = pool[receiverIdx];

  // 1. Read sender aggregates
  const aggRes = http.get(
    `${BASE_URL}/api/v1/accounts/${sender.account.id}/aggregates`,
    { headers: { Authorization: `Bearer ${sender.token}` } }
  );
  readLatency.add(aggRes.timings.duration);
  const readOk = check(aggRes, { 'read aggregates 200': (r) => r.status === 200 });

  // 2. Execute unique transfer
  const idemKey = `ident-${__VU}-${__ITER}-${Date.now()}`;
  const transferPayload = JSON.stringify({
    fromAccountId: sender.account.id,
    toAccountId: receiver.account.id,
    toIban: receiver.account.iban,
    amount: 0.01,
    currency: 'UAH',
    description: 'Identical suite transfer',
  });
  const transferHeaders = {
    Authorization: `Bearer ${sender.token}`,
    'Content-Type': 'application/json',
    'Idempotency-Key': idemKey,
  };

  const txRes = http.post(
    `${BASE_URL}/api/v1/transactions/transfers`,
    transferPayload,
    { headers: transferHeaders }
  );
  transferLatency.add(txRes.timings.duration);
  const txOk = check(txRes, {
    'transfer 2xx': (r) => r.status >= 200 && r.status < 300,
  });

  // 3. Replay 20% of transfers with identical Idempotency-Key
  let replayOk = true;
  if (__ITER % 5 === 0 && txOk) {
    const repRes = http.post(
      `${BASE_URL}/api/v1/transactions/transfers`,
      transferPayload,
      { headers: transferHeaders }
    );
    replayLatency.add(repRes.timings.duration);
    replayOk = check(repRes, {
      'idempotent replay 2xx': (r) => r.status >= 200 && r.status < 300,
    });
    if (replayOk) idempotentReplays.add(1);
  }

  // 4. Read receiver notifications
  const notifRes = http.get(`${BASE_URL}/api/v1/notifications`, {
    headers: { Authorization: `Bearer ${receiver.token}` },
  });
  readLatency.add(notifRes.timings.duration);
  const notifOk = check(notifRes, {
    'read notifications 200': (r) => r.status === 200,
  });

  workflowErrors.add(!(readOk && txOk && replayOk && notifOk));
}