import http from 'k6/http';
import { check, sleep } from 'k6';
import { Trend, Rate } from 'k6/metrics';

const BASE_URL = __ENV.BASE_URL || 'http://localhost:8080';
const PROFILE = __ENV.PROFILE || 'compare'; // 'compare' (Lab 3) or 'hpa' (Lab 4)

const transferDuration = new Trend('transfer_duration', true);
const readDuration = new Trend('read_duration', true);
const errorRate = new Rate('errors');

export const options = {
  stages:
    PROFILE === 'hpa'
      ? [
          { duration: '20s', target: 20 },
          { duration: '90s', target: 60 },
          { duration: '30s', target: 60 },
          { duration: '15s', target: 0 },
        ]
      : [
          { duration: '10s', target: 25 },
          { duration: '40s', target: 25 },
          { duration: '10s', target: 0 },
        ],
  thresholds: {
    http_req_failed: ['rate<0.05'],
    http_req_duration: PROFILE === 'hpa' ? ['p(95)<2000'] : ['p(95)<500'],
  },
};

function loginUser(email) {
  const res = http.post(
    `${BASE_URL}/api/v1/auth/login`,
    JSON.stringify({ email: email, password: 'Client#2026!' }),
    { headers: { 'Content-Type': 'application/json' } }
  );
  check(res, { [`login ${email} status 200`]: (r) => r.status === 200 });
  const body = res.json();
  return body.accessToken || body.token || (body.data && body.data.accessToken);
}

function getPrimaryAccount(token) {
  const res = http.get(`${BASE_URL}/api/v1/accounts`, {
    headers: { Authorization: `Bearer ${token}` },
  });
  const body = res.json();
  const list = Array.isArray(body) ? body : body.items || body.data || [];
  return list[0];
}

export function setup() {
  const aliceToken = loginUser('alice@onlinebanking.local');
  const bobToken = loginUser('bob@onlinebanking.local');
  const aliceAcc = getPrimaryAccount(aliceToken);
  const bobAcc = getPrimaryAccount(bobToken);

  return {
    aliceToken,
    bobToken,
    aliceAccId: aliceAcc.id || aliceAcc.accountId,
    bobAccId: bobAcc.id || bobAcc.accountId,
    bobIban: bobAcc.iban || bobAcc.accountNumber || '',
  };
}

export default function (data) {
  const roll = Math.random();

  if (roll < 0.40) {
    // 40% - Read accounts & aggregates
    const res = http.get(`${BASE_URL}/api/v1/accounts/${data.aliceAccId}/aggregates`, {
      headers: { Authorization: `Bearer ${data.aliceToken}` },
    });
    readDuration.add(res.timings.duration);
    const ok = check(res, { 'aggregates 200': (r) => r.status === 200 });
    errorRate.add(!ok);
  } else if (roll < 0.75) {
    // 35% - Execute transfer (exercises transaction -> account -> client -> RabbitMQ)
    const idemKey = `${__VU}-${__ITER}-${Date.now()}`;
    const payload = JSON.stringify({
      fromAccountId: data.aliceAccId,
      toAccountId: data.bobAccId,
      toIban: data.bobIban,
      amount: 0.01,
      currency: 'UAH',
      description: 'k6 benchmark transfer',
    });

    const res = http.post(`${BASE_URL}/api/v1/transactions/transfers`, payload, {
      headers: {
        Authorization: `Bearer ${data.aliceToken}`,
        'Content-Type': 'application/json',
        'Idempotency-Key': idemKey,
      },
    });
    transferDuration.add(res.timings.duration);
    const ok = check(res, {
      'transfer 2xx': (r) => r.status >= 200 && r.status < 300,
    });
    errorRate.add(!ok);
  } else {
    // 25% - Read notifications inbox
    const res = http.get(`${BASE_URL}/api/v1/notifications`, {
      headers: { Authorization: `Bearer ${data.bobToken}` },
    });
    readDuration.add(res.timings.duration);
    const ok = check(res, { 'notifications 200': (r) => r.status === 200 });
    errorRate.add(!ok);
  }

  if (PROFILE !== 'hpa') {
    sleep(0.1);
  }
}