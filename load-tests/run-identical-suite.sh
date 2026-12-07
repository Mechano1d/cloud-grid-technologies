#!/usr/bin/env bash
set -euo pipefail

mkdir -p load-tests/results

# Always ensure k3s is restarted if the script exits or is interrupted
trap 'sudo systemctl start k3s >/dev/null 2>&1 || true' EXIT

export POSTGRES_PASSWORD="${POSTGRES_PASSWORD:-BankingPass2026}"
export RABBITMQ_PASSWORD="${RABBITMQ_PASSWORD:-RabbitPass2026}"
export JWT_SECRET_KEY="${JWT_SECRET_KEY:-SuperSecretJwtKeyForOnlineBanking2026!}"
export INTERNAL_API_KEY="${INTERNAL_API_KEY:-InternalServiceKey2026!}"
export DB_SEED_ON_STARTUP=true

wait_for_url() {
  local url="$1"
  echo "Waiting for $url ..."
  for _ in $(seq 1 45); do
    if [[ "$(curl -s -o /dev/null -w "%{http_code}" "$url")" == "200" ]]; then
      return 0
    fi
    sleep 2
  done
  echo "ERROR: Timed out waiting for $url"
  exit 1
}

run_k6() {
  local base_url="$1"
  local out_file="$2"
  set +e
  k6 run -e BASE_URL="$base_url" \
    --summary-export="$out_file" \
    load-tests/identical-workload.js
  local rc=$?
  set -e
  # Exit code 99 means a threshold was breached, which is valid data for comparison
  if [[ $rc -ne 0 && $rc -ne 99 ]]; then
    echo "ERROR: k6 aborted with exit code $rc"
    exit $rc
  fi
}

echo "=== 1/3: Benchmarking Lab 3 Monolith (docker-compose.yml) ==="
sudo systemctl stop k3s || true
docker compose -f docker-compose.microservices.yml down -v --remove-orphans >/dev/null 2>&1 || true
docker compose -f docker-compose.yml down -v --remove-orphans >/dev/null 2>&1 || true

docker compose -f docker-compose.yml up -d --build
wait_for_url "http://localhost:8080/health"
run_k6 "http://localhost:8080" "load-tests/results/monolith.json"
docker compose -f docker-compose.yml down -v

echo "=== 2/3: Benchmarking Lab 3 Microservices (docker-compose.microservices.yml) ==="
docker compose -f docker-compose.microservices.yml up -d --build
wait_for_url "http://localhost:8080/health/transactions"
run_k6 "http://localhost:8080" "load-tests/results/microservices-compose.json"
docker compose -f docker-compose.microservices.yml down -v

echo "=== 3/3: Benchmarking Lab 4 Kubernetes (k3s) ==="
sudo systemctl start k3s
sudo kubectl wait --for=condition=ready pod --all -n banking --timeout=120s
sudo kubectl scale deployment/transaction-service --replicas=1 -n banking >/dev/null 2>&1 || true
wait_for_url "http://localhost:30080/health/transactions"

run_k6 "http://localhost:30080" "load-tests/results/kubernetes-k3s.json"

echo "=== Generating Side-by-Side Comparison Report ==="
python3 - << 'PY' | tee load-tests/results/comparison.md
import json

targets = [
    ("Lab 3 Monolith (Compose)", "load-tests/results/monolith.json"),
    ("Lab 3 Microservices (Compose)", "load-tests/results/microservices-compose.json"),
    ("Lab 4 Microservices (k3s)", "load-tests/results/kubernetes-k3s.json"),
]

print("| Architecture | Achieved RPS | Avg Latency | p50 Latency | p95 Latency | Transfer p95 | Replay p95 | Workflow Error Rate |")
print("|---|---:|---:|---:|---:|---:|---:|---:|")

for label, path in targets:
    with open(path) as f:
        m = json.load(f)["metrics"]
    rps = m["http_reqs"]["rate"]
    avg = m["http_req_duration"]["avg"]
    p50 = m["http_req_duration"]["med"]
    p95 = m["http_req_duration"]["p(95)"]
    tx_p95 = m["transfer_latency_ms"]["p(95)"]
    rep_p95 = m.get("idempotency_replay_ms", {}).get("p(95)", 0.0)
    err = m["workflow_errors"]["value"] * 100
    print(f"| {label} | {rps:.1f} req/s | {avg:.1f} ms | {p50:.1f} ms | {p95:.1f} ms | {tx_p95:.1f} ms | {rep_p95:.1f} ms | {err:.2f}% |")
PY