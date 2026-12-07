import type {
  Account,
  AccountAggregates,
  AccountHold,
  AccountLimits,
  AuthResponse,
  BalanceLedgerPage,
  Client,
  ClientSession,
  ClientStatusHistory,
  ClientStatus,
  Currency,
  HealthCheck,
  KycDocument,
  NotificationPage,
  NotificationPreferences,
  PaymentTemplate,
  Session,
  TransactionCategory,
  Transaction,
  TransactionPage,
} from "./types";

const apiBaseUrl = (import.meta.env.VITE_API_BASE_URL ?? "http://localhost:8080").replace(/\/$/, "");

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null;
}

export class ApiError extends Error {
  constructor(
    message: string,
    public readonly status: number,
    public readonly code?: string,
    public readonly correlationId?: string,
  ) {
    super(message);
    this.name = "ApiError";
  }
}

async function request<T>(
  path: string,
  options: RequestInit = {},
  session?: Session | null,
): Promise<T> {
  const headers = new Headers(options.headers);
  const correlationId = createRequestId();
  headers.set("Accept", "application/json");
  headers.set("X-Correlation-Id", correlationId);
  if (options.body !== undefined) {
    headers.set("Content-Type", "application/json");
  }
  if (session?.accessToken) {
    headers.set("Authorization", `Bearer ${session.accessToken}`);
  }

  let response: Response;
  try {
    response = await fetch(`${apiBaseUrl}${path}`, { ...options, headers });
  } catch (error) {
    if (error instanceof TypeError) {
      throw new Error("Не вдалося з'єднатися з сервером. Перевірте, чи API запущено.");
    }
    throw error;
  }

  if (!response.ok) {
    const body = await response.text();
    let problem: unknown = null;
    if (body) {
      try {
        problem = JSON.parse(body) as unknown;
      } catch {
        problem = null;
      }
    }
    const details = isRecord(problem) ? problem : undefined;
    const message =
      (typeof details?.detail === "string" && details.detail) ||
      (typeof details?.title === "string" && details.title) ||
      `Помилка запиту (${response.status}).`;
    const code = typeof details?.code === "string" ? details.code : undefined;
    throw new ApiError(
      message,
      response.status,
      code,
      response.headers.get("X-Correlation-Id") ?? correlationId,
    );
  }

  if (response.status === 204) return undefined as T;
  const body = await response.text();
  if (!body) return undefined as T;
  return JSON.parse(body) as T;
}

function createRequestId(): string {
  return typeof crypto !== "undefined" && typeof crypto.randomUUID === "function"
    ? crypto.randomUUID()
    : `${Date.now()}-${Math.random().toString(16).slice(2)}`;
}

export const api = {
  login(email: string, password: string) {
    return request<AuthResponse>("/api/v1/auth/login", {
      method: "POST",
      body: JSON.stringify({ email, password }),
    });
  },

  refresh(refreshToken: string) {
    return request<AuthResponse>("/api/v1/auth/refresh", {
      method: "POST",
      body: JSON.stringify({ refreshToken }),
    });
  },

  logout(session: Session) {
    if (!session.refreshToken) {
      return Promise.reject(new Error("Серверне відкликання неможливе без refresh-токена."));
    }
    return request<void>(
      "/api/v1/auth/logout",
      { method: "POST", body: JSON.stringify({ refreshToken: session.refreshToken }) },
      session,
    );
  },

  logoutAll(session: Session) {
    return request<void>("/api/v1/auth/logout-all", { method: "POST" }, session);
  },

  getSessions(session: Session) {
    return request<ClientSession[]>("/api/v1/auth/sessions", {}, session);
  },

  register(input: {
    fullName: string;
    email: string;
    phone: string;
    birthDate: string;
    taxId: string;
    password: string;
  }) {
    return request<AuthResponse>("/api/v1/auth/register", {
      method: "POST",
      body: JSON.stringify(input),
    });
  },

  getMe(session: Session) {
    return request<Client>("/api/v1/clients/me", {}, session);
  },

  getAccounts(session: Session) {
    return request<Account[]>("/api/v1/accounts", {}, session);
  },

  getAccount(session: Session, accountId: string) {
    return request<Account>(`/api/v1/accounts/${encodeURIComponent(accountId)}`, {}, session);
  },

  openAccount(session: Session, currency: Currency, accountType: "Checking" | "Savings" = "Checking") {
    return request<Account>(
      "/api/v1/accounts",
      { method: "POST", body: JSON.stringify({ currency, initialDeposit: 0, accountType }) },
      session,
    );
  },

  closeAccount(session: Session, accountId: string) {
    return request<Account>(`/api/v1/accounts/${accountId}/close`, { method: "POST" }, session);
  },

  freezeAccount(session: Session, accountId: string, reason: string) {
    return request<Account>(
      `/api/v1/accounts/${encodeURIComponent(accountId)}/freeze`,
      { method: "POST", body: JSON.stringify({ reason }) },
      session,
    );
  },

  unfreezeAccount(session: Session, accountId: string) {
    return request<Account>(
      `/api/v1/accounts/${encodeURIComponent(accountId)}/unfreeze`,
      { method: "POST" },
      session,
    );
  },

  getAccountLimits(session: Session, accountId: string) {
    return request<AccountLimits>(`/api/v1/accounts/${encodeURIComponent(accountId)}/limits`, {}, session);
  },

  updateAccountLimits(
    session: Session,
    accountId: string,
    limits: { singleTransferLimit: number; dailyTransferLimit: number },
  ) {
    return request<AccountLimits>(
      `/api/v1/accounts/${encodeURIComponent(accountId)}/limits`,
      { method: "PUT", body: JSON.stringify(limits) },
      session,
    );
  },

  getHolds(session: Session, accountId: string) {
    return request<AccountHold[]>(`/api/v1/accounts/${encodeURIComponent(accountId)}/holds`, {}, session);
  },

  placeHold(
    session: Session,
    accountId: string,
    input: { amount: number; reason: string; expiresAtUtc?: string },
  ) {
    return request<AccountHold>(
      `/api/v1/accounts/${encodeURIComponent(accountId)}/holds`,
      { method: "POST", body: JSON.stringify(input) },
      session,
    );
  },

  resolveHold(session: Session, accountId: string, holdId: string, action: "capture" | "release") {
    return request<AccountHold>(
      `/api/v1/accounts/${encodeURIComponent(accountId)}/holds/${encodeURIComponent(holdId)}/${action}`,
      { method: "POST" },
      session,
    );
  },

  getLedger(session: Session, accountId: string, page: number) {
    const query = new URLSearchParams({ page: String(page), pageSize: "10" });
    return request<BalanceLedgerPage>(
      `/api/v1/accounts/${encodeURIComponent(accountId)}/ledger?${query}`,
      {},
      session,
    );
  },

  getAggregates(session: Session, accountId: string, periodMonths: number) {
    const query = new URLSearchParams({ periodMonths: String(periodMonths) });
    return request<AccountAggregates>(
      `/api/v1/accounts/${encodeURIComponent(accountId)}/aggregates?${query}`,
      {},
      session,
    );
  },

  createTransfer(
    session: Session,
    input: {
      fromAccountId: string;
      toIban: string;
      amount: number;
      description?: string;
      categoryCode?: string;
    },
  ) {
    return request<Transaction>(
      "/api/v1/transactions/transfers",
      {
        method: "POST",
        headers: { "Idempotency-Key": createRequestId() },
        body: JSON.stringify(input),
      },
      session,
    );
  },

  getTransactions(session: Session, accountId: string | null, page: number) {
    const query = new URLSearchParams({ page: String(page), pageSize: "10" });
    if (accountId) query.set("accountId", accountId);
    return request<TransactionPage>(`/api/v1/transactions?${query}`, {}, session);
  },

  getTransaction(session: Session, transactionId: string) {
    return request<Transaction>(
      `/api/v1/transactions/${encodeURIComponent(transactionId)}`,
      {},
      session,
    );
  },

  getCategories(session: Session) {
    return request<TransactionCategory[]>("/api/v1/transactions/categories", {}, session);
  },

  getTemplates(session: Session) {
    return request<PaymentTemplate[]>("/api/v1/transactions/templates", {}, session);
  },

  createTemplate(
    session: Session,
    input: {
      name: string;
      toIban: string;
      defaultAmount?: number;
      description?: string;
      categoryCode?: string;
    },
  ) {
    return request<PaymentTemplate>(
      "/api/v1/transactions/templates",
      { method: "POST", body: JSON.stringify(input) },
      session,
    );
  },

  deleteTemplate(session: Session, templateId: string) {
    return request<void>(
      `/api/v1/transactions/templates/${encodeURIComponent(templateId)}`,
      { method: "DELETE" },
      session,
    );
  },

  executeTemplate(
    session: Session,
    templateId: string,
    input: { fromAccountId: string; amount?: number; description?: string },
  ) {
    return request<Transaction>(
      `/api/v1/transactions/templates/${encodeURIComponent(templateId)}/execute`,
      {
        method: "POST",
        headers: { "Idempotency-Key": createRequestId() },
        body: JSON.stringify(input),
      },
      session,
    );
  },

  getClients(session: Session) {
    return request<Client[]>("/api/v1/clients", {}, session);
  },

  updateClientStatus(session: Session, clientId: string, status: ClientStatus, reason?: string) {
    return request<Client>(
      `/api/v1/clients/${encodeURIComponent(clientId)}/status`,
      { method: "PATCH", body: JSON.stringify({ status, ...(reason ? { reason } : {}) }) },
      session,
    );
  },

  getStatusHistory(session: Session, clientId: string) {
    return request<ClientStatusHistory[]>(
      `/api/v1/clients/${encodeURIComponent(clientId)}/status-history`,
      {},
      session,
    );
  },

  getKycDocuments(session: Session) {
    return request<KycDocument[]>("/api/v1/clients/me/kyc", {}, session);
  },

  submitKyc(session: Session, input: { documentType: string; documentNumber: string }) {
    return request<KycDocument>(
      "/api/v1/clients/me/kyc",
      { method: "POST", body: JSON.stringify(input) },
      session,
    );
  },

  getPendingKyc(session: Session) {
    return request<KycDocument[]>("/api/v1/clients/kyc/pending", {}, session);
  },

  reviewKyc(session: Session, documentId: string, approved: boolean, note: string) {
    return request<KycDocument>(
      `/api/v1/clients/kyc/${encodeURIComponent(documentId)}/review`,
      { method: "PATCH", body: JSON.stringify({ approved, note }) },
      session,
    );
  },

  getNotifications(session: Session, unreadOnly: boolean, page: number) {
    const query = new URLSearchParams({
      unreadOnly: String(unreadOnly),
      page: String(page),
      pageSize: "10",
    });
    return request<NotificationPage>(`/api/v1/notifications?${query}`, {}, session);
  },

  markNotificationRead(session: Session, notificationId: string) {
    return request<NotificationPage["items"][number]>(
      `/api/v1/notifications/${encodeURIComponent(notificationId)}/read`,
      { method: "PATCH" },
      session,
    );
  },

  getNotificationPreferences(session: Session) {
    return request<NotificationPreferences>("/api/v1/notifications/preferences", {}, session);
  },

  updateNotificationPreferences(
    session: Session,
    preferences: Omit<NotificationPreferences, "clientId" | "updatedAtUtc">,
  ) {
    return request<NotificationPreferences>(
      "/api/v1/notifications/preferences",
      { method: "PUT", body: JSON.stringify(preferences) },
      session,
    );
  },

  getHealth(path: string) {
    return request<HealthCheck>(path);
  },
};

export function createSession(auth: AuthResponse): Session {
  const now = Date.now();
  return {
    ...auth,
    expiresAt: now + auth.expiresInSeconds * 1000,
    ...(auth.refreshToken && auth.refreshTokenExpiresInSeconds
      ? { refreshTokenExpiresAt: now + auth.refreshTokenExpiresInSeconds * 1000 }
      : {}),
  };
}
