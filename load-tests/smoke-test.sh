#!/usr/bin/env bash
set -euo pipefail

BASE_URL="${BASE_URL:-http://localhost:8080}"
ARCH="${ARCH:-microservices}" # monolith | microservices | k8s

echo "=== Running Smoke Test against $BASE_URL (mode: $ARCH) ==="

# 1. Health & Security Boundary Checks
if [[ "$ARCH" == "monolith" ]]; then
  for path in /health /worker-health; do
    code=$(curl -s -o /dev/null -w "%{http_code}" "$BASE_URL$path")
    echo "GET $path -> $code"
    [[ "$code" == "200" ]] || { echo "FAIL: Expected 200 on $path"; exit 1; }
  done
else
  for path in /health/clients /health/accounts /health/transactions /health/notifications; do
    code=$(curl -s -o /dev/null -w "%{http_code}" "$BASE_URL$path")
    echo "GET $path -> $code"
    [[ "$code" == "200" ]] || { echo "FAIL: Expected 200 on $path"; exit 1; }
  done

  internal_code=$(curl -s -o /dev/null -w "%{http_code}" \
    "$BASE_URL/internal/clients/11111111-1111-1111-1111-111111111102/status")
  echo "GET /internal/... -> $internal_code (expected 403)"
  [[ "$internal_code" == "403" ]] || { echo "FAIL: /internal/* should be blocked with 403"; exit 1; }
fi

# 2. Authenticate Seeded Demo Users (alice & bob)
login() {
  local email="$1"
  curl -sf -X POST "$BASE_URL/api/v1/auth/login" \
    -H "Content-Type: application/json" \
    -d "{\"email\":\"$email\",\"password\":\"Client#2026!\"}"
}

ALICE_AUTH=$(login "alice@onlinebanking.local") || {
  echo "FAIL: Could not log in as alice@onlinebanking.local. Ensure Database__SeedOnStartup=true is enabled."
  exit 1
}
BOB_AUTH=$(login "bob@onlinebanking.local")

ALICE_TOKEN=$(echo "$ALICE_AUTH" | python3 -c "import sys,json; d=json.load(sys.stdin); print(d.get('accessToken') or d.get('token') or d.get('data',{}).get('accessToken',''))")
BOB_TOKEN=$(echo "$BOB_AUTH" | python3 -c "import sys,json; d=json.load(sys.stdin); print(d.get('accessToken') or d.get('token') or d.get('data',{}).get('accessToken',''))")

[[ -n "$ALICE_TOKEN" && -n "$BOB_TOKEN" ]] || { echo "FAIL: Failed to extract JWT tokens"; exit 1; }
echo "Authenticated Alice and Bob successfully."

# 3. Fetch Accounts
ALICE_ACCOUNTS=$(curl -sf "$BASE_URL/api/v1/accounts" -H "Authorization: Bearer $ALICE_TOKEN")
BOB_ACCOUNTS=$(curl -sf "$BASE_URL/api/v1/accounts" -H "Authorization: Bearer $BOB_TOKEN")

ALICE_ACC_ID=$(echo "$ALICE_ACCOUNTS" | python3 -c "import sys,json; d=json.load(sys.stdin); items=d if isinstance(d,list) else d.get('items',d.get('data',[])); print(items[0].get('id') or items[0].get('accountId'))")
BOB_ACC_ID=$(echo "$BOB_ACCOUNTS" | python3 -c "import sys,json; d=json.load(sys.stdin); items=d if isinstance(d,list) else d.get('items',d.get('data',[])); print(items[0].get('id') or items[0].get('accountId'))")
BOB_IBAN=$(echo "$BOB_ACCOUNTS" | python3 -c "import sys,json; d=json.load(sys.stdin); items=d if isinstance(d,list) else d.get('items',d.get('data',[])); print(items[0].get('iban') or items[0].get('accountNumber',''))")

echo "Alice Account: $ALICE_ACC_ID | Bob Account: $BOB_ACC_ID ($BOB_IBAN)"

# 4. Execute Transfer (Outbox -> RabbitMQ -> Notification Consumer)
IDEM_KEY=$(cat /proc/sys/kernel/random/uuid)
TRANSFER_CODE=$(curl -s -o /tmp/transfer_resp.json -w "%{http_code}" \
  -X POST "$BASE_URL/api/v1/transactions/transfers" \
  -H "Authorization: Bearer $ALICE_TOKEN" \
  -H "Content-Type: application/json" \
  -H "Idempotency-Key: $IDEM_KEY" \
  -d "{\"fromAccountId\":\"$ALICE_ACC_ID\",\"toAccountId\":\"$BOB_ACC_ID\",\"toIban\":\"$BOB_IBAN\",\"amount\":1.00,\"currency\":\"UAH\",\"description\":\"Smoke test transfer\"}")

echo "POST /api/v1/transactions/transfers -> $TRANSFER_CODE"
[[ "$TRANSFER_CODE" == "200" || "$TRANSFER_CODE" == "201" || "$TRANSFER_CODE" == "202" ]] || {
  cat /tmp/transfer_resp.json; echo ""; exit 1;
}

# 5. Verify Async Notification & Aggregates
sleep 2
NOTIF_CODE=$(curl -s -o /dev/null -w "%{http_code}" "$BASE_URL/api/v1/notifications" -H "Authorization: Bearer $BOB_TOKEN")
AGG_CODE=$(curl -s -o /dev/null -w "%{http_code}" "$BASE_URL/api/v1/accounts/$ALICE_ACC_ID/aggregates" -H "Authorization: Bearer $ALICE_TOKEN")

echo "GET /api/v1/notifications -> $NOTIF_CODE"
echo "GET /api/v1/accounts/$ALICE_ACC_ID/aggregates -> $AGG_CODE"
[[ "$NOTIF_CODE" == "200" && "$AGG_CODE" == "200" ]] || { echo "FAIL: Post-transfer read check failed"; exit 1; }

echo "=== ALL SMOKE CHECKS PASSED ==="
EOF