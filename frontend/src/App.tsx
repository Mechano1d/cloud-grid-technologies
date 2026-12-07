import { useEffect, useMemo, useState } from "react";
import type { FormEvent } from "react";
import { api, ApiError, createSession } from "./api";
import type {
  Account,
  AccountAggregates,
  AccountHold,
  AccountLimits,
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
  Transaction,
  TransactionCategory,
  TransactionPage,
} from "./types";

type Page =
  | "overview"
  | "transfer"
  | "history"
  | "accounts"
  | "analytics"
  | "notifications"
  | "settings"
  | "health"
  | "admin";
type AuthMode = "login" | "register";

const SESSION_KEY = "online-banking-session";
const PAGE_LABELS: Record<Page, string> = {
  overview: "Огляд",
  transfer: "Переказ",
  history: "Історія",
  accounts: "Рахунки",
  analytics: "Аналітика",
  notifications: "Сповіщення",
  settings: "Профіль і безпека",
  health: "Стан сервісів",
  admin: "Клієнти",
};

function readSession(): Session | null {
  const saved = localStorage.getItem(SESSION_KEY);
  if (!saved) return null;

  try {
    const value: unknown = JSON.parse(saved);
    const record = typeof value === "object" && value !== null
      ? value as Record<string, unknown>
      : null;
    if (
      record &&
      typeof record.accessToken === "string" &&
      typeof record.clientId === "string" &&
      (record.role === "Admin" || record.role === "Client") &&
      typeof record.expiresInSeconds === "number" &&
      typeof record.expiresAt === "number" &&
      record.expiresAt > Date.now() &&
      (record.refreshToken === undefined || typeof record.refreshToken === "string") &&
      (record.refreshTokenExpiresInSeconds === undefined ||
        typeof record.refreshTokenExpiresInSeconds === "number") &&
      (record.refreshTokenExpiresAt === undefined || typeof record.refreshTokenExpiresAt === "number")
    ) {
      return {
        accessToken: record.accessToken,
        clientId: record.clientId,
        role: record.role,
        expiresInSeconds: record.expiresInSeconds,
        expiresAt: record.expiresAt,
        ...(typeof record.refreshToken === "string" ? { refreshToken: record.refreshToken } : {}),
        ...(typeof record.refreshTokenExpiresInSeconds === "number"
          ? { refreshTokenExpiresInSeconds: record.refreshTokenExpiresInSeconds }
          : {}),
        ...(typeof record.refreshTokenExpiresAt === "number"
          ? { refreshTokenExpiresAt: record.refreshTokenExpiresAt }
          : {}),
      };
    }
  } catch {
    localStorage.removeItem(SESSION_KEY);
    return null;
  }

  localStorage.removeItem(SESSION_KEY);
  return null;
}

function formatMoney(value: number, currency: Currency): string {
  return new Intl.NumberFormat("uk-UA", {
    style: "currency",
    currency,
    minimumFractionDigits: 2,
  }).format(value);
}

function formatDate(value: string): string {
  return new Intl.DateTimeFormat("uk-UA", {
    dateStyle: "medium",
    timeStyle: "short",
  }).format(new Date(value));
}

function errorText(error: unknown, fallback: string): string {
  if (error instanceof ApiError && error.correlationId) {
    return `${error.message} (ID запиту: ${error.correlationId})`;
  }
  if (error instanceof Error && error.message) return error.message;
  return fallback;
}

export default function App() {
  const [session, setSession] = useState<Session | null>(readSession);
  const [client, setClient] = useState<Client | null>(null);
  const [accounts, setAccounts] = useState<Account[]>([]);
  const [page, setPage] = useState<Page>("overview");
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");

  useEffect(() => {
    if (!session) return;
    let active = true;
    setLoading(true);
    Promise.all([api.getMe(session), api.getAccounts(session)])
      .then(([profile, ownAccounts]) => {
        if (!active) return;
        setClient(profile);
        setAccounts(ownAccounts);
        setError("");
      })
      .catch((reason: unknown) => {
        if (!active) return;
        if (reason instanceof ApiError && reason.status === 401) {
          signOut();
          setError("Сеанс завершився. Увійдіть знову.");
          return;
        }
        setError(errorText(reason, "Не вдалося завантажити дані рахунку."));
      })
      .finally(() => {
        if (active) setLoading(false);
      });
    return () => {
      active = false;
    };
  }, [session]);

  useEffect(() => {
    const refreshToken = session?.refreshToken;
    if (!session || !refreshToken) return;
    const delay = Math.max(0, session.expiresAt - Date.now() - 30_000);
    const timer = window.setTimeout(() => {
      api.refresh(refreshToken)
        .then((auth) => {
          if (!auth.refreshToken) {
            throw new Error("Сервер не повернув ротований refresh-токен.");
          }
          const nextSession = createSession(auth);
          localStorage.setItem(SESSION_KEY, JSON.stringify(nextSession));
          setSession(nextSession);
        })
        .catch((reason: unknown) => {
          localStorage.removeItem(SESSION_KEY);
          setSession(null);
          setClient(null);
          setAccounts([]);
          setError(`Сесію не вдалося оновити: ${errorText(reason, "увійдіть знову.")}`);
        });
    }, delay);
    return () => window.clearTimeout(timer);
  }, [session]);

  async function signOut(revokeAll = false) {
    let logoutError = "";
    if (session) {
      try {
        if (revokeAll) await api.logoutAll(session);
        else await api.logout(session);
      } catch (reason) {
        logoutError = `Не вдалося відкликати серверну сесію: ${errorText(reason, "спробуйте ще раз.")}`;
      }
    }
    localStorage.removeItem(SESSION_KEY);
    setSession(null);
    setClient(null);
    setAccounts([]);
    setPage("overview");
    setNotice("");
    setError(logoutError);
  }

  function acceptSession(auth: Parameters<typeof createSession>[0]) {
    const nextSession = createSession(auth);
    localStorage.setItem(SESSION_KEY, JSON.stringify(nextSession));
    setError("");
    setNotice("");
    setSession(nextSession);
  }

  async function refreshAccounts() {
    if (!session) return;
    setAccounts(await api.getAccounts(session));
  }

  if (!session) {
    return (
      <AuthScreen
        initialError={error}
        onAuthenticated={acceptSession}
        onError={setError}
      />
    );
  }

  const totalByCurrency = accounts
    .filter((account) => account.status === "Active")
    .reduce<Record<Currency, number>>(
      (totals, account) => {
        totals[account.currency] += account.availableBalance;
        return totals;
      },
      { UAH: 0, USD: 0, EUR: 0 },
    );

  return (
    <div className="app-shell">
      <aside className="sidebar">
        <a className="brand" href="#" onClick={() => setPage("overview")} aria-label="Online Banking — огляд">
          <span className="brand-mark">o</span>
          <span>online<span className="brand-light">bank</span></span>
        </a>
        <div className="sidebar-caption">МЕНЮ</div>
        <nav className="side-nav" aria-label="Головна навігація">
          {(Object.keys(PAGE_LABELS) as Page[])
            .filter((item) => item !== "admin" || session.role === "Admin")
            .map((item) => (
              <button
                className={`nav-item ${page === item ? "active" : ""}`}
                key={item}
                onClick={() => {
                  setPage(item);
                  setError("");
                  setNotice("");
                }}
              >
                <span className="nav-indicator" />
                {PAGE_LABELS[item]}
                {item === "accounts" && <span className="nav-count">{accounts.length}</span>}
              </button>
            ))}
        </nav>
        <div className="sidebar-bottom">
          <div className="secure-note"><span className="secure-dot" /> Захищене з'єднання</div>
          <button className="profile-button" onClick={() => void signOut()}>
            <span className="avatar">{client?.fullName.charAt(0).toUpperCase() ?? "U"}</span>
            <span className="profile-copy">
              <strong>{client?.fullName ?? "Мій профіль"}</strong>
              <small>{session.role === "Admin" ? "Адміністратор" : "Клієнт"} · Вийти</small>
            </span>
            <span aria-hidden="true">↗</span>
          </button>
        </div>
      </aside>

      <main className="main-content">
        <header className="topbar">
          <div className="breadcrumb"><span>Особистий кабінет</span><b>/</b>{PAGE_LABELS[page]}</div>
          <div className="topbar-right">
            <HealthIndicator />
            <span className="topbar-date">{new Intl.DateTimeFormat("uk-UA", { dateStyle: "long" }).format(new Date())}</span>
          </div>
        </header>

        <div className="page-wrap">
          <div className="page-heading">
            <div>
              <p className="eyebrow">{session.role === "Admin" ? "ПАНЕЛЬ АДМІНІСТРАТОРА" : "ВАШІ ФІНАНСИ"}</p>
              <h1>{page === "overview" ? `Вітаємо, ${client?.fullName.split(" ")[0] ?? "користувачу"}` : PAGE_LABELS[page]}</h1>
              <p className="page-subtitle">{pageSubtitle(page)}</p>
            </div>
            <span className="secure-badge">●&nbsp; Безпечний банкінг</span>
          </div>

          {error && <div className="alert alert-error" role="alert">{error}</div>}
          {notice && <div className="alert alert-success" role="status">{notice}</div>}

          {loading && accounts.length === 0 ? (
            <div className="loading-panel"><span className="spinner" /> Завантажуємо дані…</div>
          ) : (
            <>
              {page === "overview" && (
                <Overview
                  accounts={accounts}
                  totals={totalByCurrency}
                  onNavigate={setPage}
                />
              )}
              {page === "accounts" && (
                <Accounts
                  accounts={accounts}
                  session={session}
                  onRefresh={refreshAccounts}
                  onError={setError}
                  onNotice={setNotice}
                />
              )}
              {page === "transfer" && (
                <Transfer
                  accounts={accounts}
                  session={session}
                  onSuccess={async () => {
                    await refreshAccounts();
                    setNotice("Переказ успішно виконано.");
                    setPage("history");
                  }}
                  onError={setError}
                />
              )}
              {page === "history" && (
                <History accounts={accounts} session={session} onError={setError} />
              )}
              {page === "analytics" && (
                <Analytics accounts={accounts} session={session} onError={setError} />
              )}
              {page === "notifications" && (
                <Notifications session={session} onError={setError} onNotice={setNotice} />
              )}
              {page === "settings" && (
                <ProfileSecurity
                  client={client}
                  session={session}
                  onError={setError}
                  onNotice={setNotice}
                  onSignOut={signOut}
                />
              )}
              {page === "health" && <HealthDashboard />}
              {page === "admin" && session.role === "Admin" && (
                <AdminClients session={session} onError={setError} onNotice={setNotice} />
              )}
            </>
          )}
        </div>
      </main>
    </div>
  );
}

function pageSubtitle(page: Page): string {
  const subtitles: Record<Page, string> = {
    overview: "Усі важливі фінансові дані — в одному місці.",
    transfer: "Переказуйте кошти між рахунками онлайн.",
    history: "Переглядайте виконані та відхилені операції.",
    accounts: "Керуйте рахунками та їхніми залишками.",
    analytics: "Агреговані доходи, витрати та витрати за категоріями.",
    notifications: "Переглядайте системні сповіщення та їхні налаштування.",
    settings: "Перевіряйте KYC-статус, активні сесії та параметри безпеки.",
    health: "Стан публічних health-check маршрутів системи.",
    admin: "Перегляд клієнтів і керування їхнім доступом.",
  };
  return subtitles[page];
}

function AuthScreen({
  initialError,
  onAuthenticated,
  onError,
}: {
  initialError: string;
  onAuthenticated: (auth: Parameters<typeof createSession>[0]) => void;
  onError: (message: string) => void;
}) {
  const [mode, setMode] = useState<AuthMode>("login");
  const [submitting, setSubmitting] = useState(false);
  const [message, setMessage] = useState(initialError);
  const [form, setForm] = useState({
    fullName: "",
    email: "",
    phone: "",
    birthDate: "",
    taxId: "",
    password: "",
  });

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setSubmitting(true);
    setMessage("");
    onError("");
    try {
      const auth = mode === "login"
        ? await api.login(form.email, form.password)
        : await api.register(form);
      onAuthenticated(auth);
    } catch (reason) {
      setMessage(errorText(reason, "Не вдалося виконати запит."));
    } finally {
      setSubmitting(false);
    }
  }

  function update(field: keyof typeof form, value: string) {
    setForm((current) => ({ ...current, [field]: value }));
  }

  return (
    <main className="auth-page">
      <div className="auth-aside">
        <a className="brand auth-brand" href="#"><span className="brand-mark">o</span><span>online<span className="brand-light">bank</span></span></a>
        <div className="auth-pitch">
          <p className="eyebrow">ВАШІ ГРОШІ. ВАШІ ПРАВИЛА.</p>
          <h1>Банкінг,<br />що працює<br /><em>для вас.</em></h1>
          <p>Керуйте рахунками та переказуйте кошти — без зайвих кроків і в будь-який час.</p>
        </div>
        <div className="auth-footer">Захищено сучасним шифруванням <span>·</span> © Online Banking</div>
      </div>
      <div className="auth-main">
        <div className="auth-card">
          <div className="auth-tabs" role="tablist" aria-label="Аутентифікація">
            <button type="button" className={mode === "login" ? "selected" : ""} onClick={() => { setMode("login"); setMessage(""); }}>Увійти</button>
            <button type="button" className={mode === "register" ? "selected" : ""} onClick={() => { setMode("register"); setMessage(""); }}>Створити акаунт</button>
          </div>
          <h2>{mode === "login" ? "З поверненням" : "Відкрийте свій рахунок"}</h2>
          <p className="auth-description">{mode === "login" ? "Увійдіть, щоб продовжити роботу з рахунками." : "Заповніть дані, щоб зареєструватися в системі."}</p>
          {message && <div className="alert alert-error" role="alert">{message}</div>}
          <form onSubmit={submit} className="form-stack">
            {mode === "register" && (
              <>
                <label>Повне ім’я<input autoComplete="name" required minLength={2} maxLength={200} value={form.fullName} onChange={(event) => update("fullName", event.target.value)} placeholder="Ім’я Прізвище" /></label>
                <div className="form-row">
                  <label>Телефон<input autoComplete="tel" type="tel" required value={form.phone} onChange={(event) => update("phone", event.target.value)} placeholder="+380671234567" /></label>
                  <label>Дата народження<input type="date" required value={form.birthDate} onChange={(event) => update("birthDate", event.target.value)} /></label>
                </div>
                <label>Ідентифікаційний номер<input required minLength={8} maxLength={20} value={form.taxId} onChange={(event) => update("taxId", event.target.value)} /></label>
              </>
            )}
            <label>Email<input autoComplete="email" type="email" required value={form.email} onChange={(event) => update("email", event.target.value)} placeholder="name@example.com" /></label>
            <label>Пароль<input autoComplete={mode === "login" ? "current-password" : "new-password"} type="password" required minLength={8} value={form.password} onChange={(event) => update("password", event.target.value)} placeholder="Щонайменше 8 символів" /></label>
            {mode === "login" && <div className="auth-hint">Для входу адміністратора використовуйте адміністраторський акаунт.</div>}
            <button className="button button-primary button-wide" disabled={submitting}>
              {submitting ? "Зачекайте…" : mode === "login" ? "Увійти в кабінет" : "Зареєструватися"}
              {!submitting && <span aria-hidden="true">→</span>}
            </button>
          </form>
          <p className="auth-legal">Продовжуючи, ви погоджуєтесь із правилами користування сервісом.</p>
        </div>
      </div>
    </main>
  );
}

function Overview({
  accounts,
  totals,
  onNavigate,
}: {
  accounts: Account[];
  totals: Record<Currency, number>;
  onNavigate: (page: Page) => void;
}) {
  const activeAccounts = accounts.filter((account) => account.status === "Active");
  return (
    <>
      <section className="balance-grid" aria-label="Доступні залишки">
        {(["UAH", "USD", "EUR"] as Currency[]).map((currency, index) => (
          <article className={`balance-card balance-${currency.toLowerCase()}`} key={currency}>
            <div className="balance-card-top"><span>{currencyLabel(currency)}</span><span className="currency-symbol">{["₴", "$", "€"][index]}</span></div>
            <strong>{formatMoney(totals[currency], currency)}</strong>
            <small>{accounts.filter((account) => account.currency === currency && account.status === "Active").length} активних рахунків</small>
          </article>
        ))}
      </section>
      <div className="section-heading">
        <div><h2>Ваші рахунки</h2><p>Короткий огляд активних рахунків</p></div>
        <button className="button button-secondary" onClick={() => onNavigate("accounts")}>Усі рахунки <span>→</span></button>
      </div>
      <AccountCards accounts={activeAccounts.slice(0, 3)} />
      {activeAccounts.length === 0 && <EmptyState title="Рахунків поки немає" description="Створіть рахунок, щоб почати користуватися банкінгом." action="Відкрити рахунок" onClick={() => onNavigate("accounts")} />}
      <section className="quick-transfer">
        <div className="quick-icon">↗</div>
        <div><strong>Потрібно переказати кошти?</strong><p>Швидкий внутрішній переказ за IBAN отримувача.</p></div>
        <button className="button button-primary" onClick={() => onNavigate("transfer")}>Зробити переказ <span>→</span></button>
      </section>
    </>
  );
}

function AccountCards({ accounts }: { accounts: Account[] }) {
  if (accounts.length === 0) return null;
  return (
    <div className="account-grid">
      {accounts.map((account) => (
        <article className="account-card" key={account.id}>
          <div className="account-card-top"><span className={`status-pill status-${account.status.toLowerCase()}`}>{account.status === "Active" ? "Активний" : account.status}</span><span className="account-type">{account.currency} · Поточний</span></div>
          <div className="account-balance">{formatMoney(account.availableBalance, account.currency)}</div>
          <div className="account-iban">{account.iban}</div>
          <div className="account-card-bottom"><span>Доступний баланс</span><span>•••• {account.iban.slice(-4)}</span></div>
        </article>
      ))}
    </div>
  );
}

function Accounts({
  accounts,
  session,
  onRefresh,
  onError,
  onNotice,
}: {
  accounts: Account[];
  session: Session;
  onRefresh: () => Promise<void>;
  onError: (message: string) => void;
  onNotice: (message: string) => void;
}) {
  const [currency, setCurrency] = useState<Currency>("UAH");
  const [accountType, setAccountType] = useState<"Checking" | "Savings">("Checking");
  const [busy, setBusy] = useState(false);
  const [selectedAccountId, setSelectedAccountId] = useState(accounts[0]?.id ?? "");
  const selectedAccount = accounts.find((account) => account.id === selectedAccountId) ?? accounts[0];

  async function openAccount(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setBusy(true);
    onError("");
    try {
      await api.openAccount(session, currency, accountType);
      await onRefresh();
      onNotice(`Відкрито новий рахунок у ${currency}.`);
    } catch (reason) {
      onError(errorText(reason, "Не вдалося відкрити рахунок."));
    } finally {
      setBusy(false);
    }
  }

  async function closeAccount(account: Account) {
    if (!window.confirm(`Закрити рахунок ${account.iban}?`)) return;
    setBusy(true);
    onError("");
    try {
      await api.closeAccount(session, account.id);
      await onRefresh();
      onNotice("Рахунок закрито.");
    } catch (reason) {
      onError(errorText(reason, "Не вдалося закрити рахунок."));
    } finally {
      setBusy(false);
    }
  }

  async function toggleFreeze(account: Account) {
    const reason = account.status === "Frozen"
      ? ""
      : window.prompt("Вкажіть причину замороження рахунку:")?.trim() ?? "";
    if (account.status !== "Frozen" && !reason) return;
    setBusy(true);
    onError("");
    try {
      if (account.status === "Frozen") await api.unfreezeAccount(session, account.id);
      else await api.freezeAccount(session, account.id, reason);
      await onRefresh();
      onNotice(account.status === "Frozen" ? "Рахунок розморожено." : "Рахунок заморожено.");
    } catch (reason) {
      onError(errorText(reason, "Не вдалося змінити стан рахунку."));
    } finally {
      setBusy(false);
    }
  }

  return (
    <>
      <section className="panel">
        <div className="section-heading panel-heading"><div><h2>Усі рахунки <span className="count-badge">{accounts.length}</span></h2><p>Баланс, валюта та статус кожного рахунку</p></div></div>
        {accounts.length > 0 ? (
          <div className="table-scroll"><table><thead><tr><th>Рахунок / IBAN</th><th>Валюта</th><th>Доступно / Баланс</th><th>Статус</th><th>Дії</th></tr></thead>
            <tbody>{accounts.map((account) => <tr key={account.id}><td><button className="text-button" onClick={() => setSelectedAccountId(account.id)}>{account.iban}</button><small className="table-secondary">Відкрито {new Intl.DateTimeFormat("uk-UA").format(new Date(account.openedAtUtc))}</small></td><td>{account.currency} · {account.accountType ?? "Checking"}</td><td>{formatMoney(account.availableBalance, account.currency)}<small className="table-secondary">Баланс {formatMoney(account.balance, account.currency)} · утримано {formatMoney(account.blockedAmount, account.currency)}</small></td><td><span className={`status-pill status-${account.status.toLowerCase()}`}>{accountStatus(account.status)}</span>{account.frozenReason && <small className="table-secondary">{account.frozenReason}</small>}</td><td>{account.status !== "Closed" && <button className="text-button" disabled={busy} onClick={() => toggleFreeze(account)}>{account.status === "Frozen" ? "Розморозити" : "Заморозити"}</button>}{" "}{account.status === "Active" && account.balance === 0 && account.blockedAmount === 0 && <button className="text-button danger-text" disabled={busy} onClick={() => closeAccount(account)}>Закрити</button>}</td></tr>)}</tbody>
          </table></div>
        ) : <p className="empty-inline">Рахунків поки немає. Відкрийте перший нижче.</p>}
      </section>
      {selectedAccount && (
        <AccountDetails
          account={selectedAccount}
          session={session}
          onRefresh={onRefresh}
          onError={onError}
          onNotice={onNotice}
        />
      )}
      <section className="panel open-account-panel">
        <div><h2>Відкрити рахунок</h2><p>Новий рахунок створюється з нульовим балансом.</p></div>
        <form className="open-account-form" onSubmit={openAccount}>
          <label htmlFor="account-currency">Валюта</label>
          <select id="account-currency" value={currency} onChange={(event) => setCurrency(event.target.value as Currency)}><option value="UAH">UAH — гривня</option><option value="USD">USD — долар США</option><option value="EUR">EUR — євро</option></select>
          <label htmlFor="account-type">Тип</label>
          <select id="account-type" value={accountType} onChange={(event) => setAccountType(event.target.value as "Checking" | "Savings")}><option value="Checking">Поточний</option><option value="Savings">Накопичувальний</option></select>
          <button className="button button-primary" disabled={busy}>Відкрити рахунок <span>→</span></button>
        </form>
      </section>
    </>
  );
}

function AccountDetails({
  account,
  session,
  onRefresh,
  onError,
  onNotice,
}: {
  account: Account;
  session: Session;
  onRefresh: () => Promise<void>;
  onError: (message: string) => void;
  onNotice: (message: string) => void;
}) {
  const [limits, setLimits] = useState<AccountLimits | null>(null);
  const [holds, setHolds] = useState<AccountHold[]>([]);
  const [ledger, setLedger] = useState<BalanceLedgerPage | null>(null);
  const [ledgerPage, setLedgerPage] = useState(1);
  const [singleLimit, setSingleLimit] = useState("");
  const [dailyLimit, setDailyLimit] = useState("");
  const [holdAmount, setHoldAmount] = useState("");
  const [holdReason, setHoldReason] = useState("");
  const [holdExpiresAt, setHoldExpiresAt] = useState("");
  const [busy, setBusy] = useState(false);

  async function loadDetails() {
    try {
      const [nextLimits, nextHolds, nextLedger] = await Promise.all([
        api.getAccountLimits(session, account.id),
        api.getHolds(session, account.id),
        api.getLedger(session, account.id, ledgerPage),
      ]);
      setLimits(nextLimits);
      setSingleLimit(String(nextLimits.singleTransferLimit));
      setDailyLimit(String(nextLimits.dailyTransferLimit));
      setHolds(nextHolds);
      setLedger(nextLedger);
    } catch (reason) {
      onError(errorText(reason, "Не вдалося завантажити деталі рахунку."));
    }
  }

  useEffect(() => {
    void loadDetails();
  }, [session, account.id, ledgerPage]);

  async function saveLimits(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setBusy(true);
    onError("");
    try {
      const updated = await api.updateAccountLimits(session, account.id, {
        singleTransferLimit: Number(singleLimit),
        dailyTransferLimit: Number(dailyLimit),
      });
      setLimits(updated);
      onNotice("Ліміти переказів оновлено.");
    } catch (reason) {
      onError(errorText(reason, "Не вдалося зберегти ліміти."));
    } finally {
      setBusy(false);
    }
  }

  async function addHold(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setBusy(true);
    onError("");
    try {
      await api.placeHold(session, account.id, {
        amount: Number(holdAmount),
        reason: holdReason.trim(),
        ...(holdExpiresAt ? { expiresAtUtc: new Date(holdExpiresAt).toISOString() } : {}),
      });
      setHoldAmount("");
      setHoldReason("");
      setHoldExpiresAt("");
      await loadDetails();
      await onRefresh();
      onNotice("Утримання коштів створено.");
    } catch (reason) {
      onError(errorText(reason, "Не вдалося створити утримання."));
    } finally {
      setBusy(false);
    }
  }

  async function resolveHold(holdId: string, action: "capture" | "release") {
    setBusy(true);
    onError("");
    try {
      await api.resolveHold(session, account.id, holdId, action);
      await loadDetails();
      await onRefresh();
      onNotice(action === "capture" ? "Утримання списано." : "Утримання знято.");
    } catch (reason) {
      onError(errorText(reason, "Не вдалося оновити утримання."));
    } finally {
      setBusy(false);
    }
  }

  return (
    <section className="account-details-grid" aria-label={`Деталі рахунку ${account.iban}`}>
      <section className="panel detail-panel">
        <div className="panel-heading"><h2>Ліміти переказів</h2><p>Максимум для вашого KYC: {limits ? `${formatMoney(limits.maxAllowedSingleLimit, account.currency)} за переказ / ${formatMoney(limits.maxAllowedDailyLimit, account.currency)} на день` : "завантаження…"}</p></div>
        <form className="form-stack detail-form" onSubmit={saveLimits}>
          <label>Ліміт одного переказу<input type="number" min="0.01" step="0.01" max={limits?.maxAllowedSingleLimit} required value={singleLimit} onChange={(event) => setSingleLimit(event.target.value)} /></label>
          <label>Денний ліміт<input type="number" min="0.01" step="0.01" max={limits?.maxAllowedDailyLimit} required value={dailyLimit} onChange={(event) => setDailyLimit(event.target.value)} /></label>
          <button className="button button-secondary" disabled={busy || !limits}>Зберегти ліміти</button>
        </form>
      </section>
      <section className="panel detail-panel">
        <div className="panel-heading"><h2>Утримання коштів <span className="count-badge">{holds.length}</span></h2><p>Доступний баланс дорівнює балансу мінус активні утримання.</p></div>
        {holds.length === 0 ? <p className="empty-inline">Утримань для рахунку немає.</p> : <div className="table-scroll"><table><thead><tr><th>Сума / причина</th><th>Статус</th><th>Дія</th></tr></thead><tbody>
          {holds.map((hold) => <tr key={hold.id}><td>{formatMoney(hold.amount, account.currency)}<small className="table-secondary">{hold.reason}</small></td><td>{hold.status}</td><td>{session.role === "Admin" && hold.status === "Active" && <><button className="text-button" disabled={busy} onClick={() => void resolveHold(hold.id, "capture")}>Списати</button>{" "}<button className="text-button" disabled={busy} onClick={() => void resolveHold(hold.id, "release")}>Зняти</button></>}</td></tr>)}
        </tbody></table></div>}
        {session.role === "Admin" && account.status === "Active" && <form className="open-account-form hold-form" onSubmit={addHold}>
          <input aria-label="Сума утримання" type="number" min="0.01" max={account.availableBalance} step="0.01" required placeholder="Сума" value={holdAmount} onChange={(event) => setHoldAmount(event.target.value)} />
          <input aria-label="Причина утримання" required maxLength={250} placeholder="Причина" value={holdReason} onChange={(event) => setHoldReason(event.target.value)} />
          <input aria-label="Дата завершення утримання" type="datetime-local" value={holdExpiresAt} onChange={(event) => setHoldExpiresAt(event.target.value)} />
          <button className="button button-secondary" disabled={busy}>Створити утримання</button>
        </form>}
      </section>
      <section className="panel detail-panel ledger-panel">
        <div className="panel-heading"><h2>Балансовий ledger</h2><p>Незмінна хронологія записів про зміни балансу.</p></div>
        {!ledger?.items.length ? <p className="empty-inline">Записів у ledger поки немає.</p> : <div className="table-scroll"><table><thead><tr><th>Дата</th><th>Тип</th><th>Зміна</th><th>Баланс після</th></tr></thead><tbody>
          {ledger.items.map((entry) => <tr key={entry.id}><td>{formatDate(entry.createdAtUtc)}</td><td>{entry.entryType}</td><td>{formatMoney(entry.amount, account.currency)}</td><td>{formatMoney(entry.balanceAfter, account.currency)}</td></tr>)}
        </tbody></table></div>}
        <div className="pagination"><span>{ledger ? `${ledger.totalCount} записів · сторінка ${ledger.page}` : "Завантаження…"}</span><div><button className="button button-secondary" disabled={ledgerPage <= 1} onClick={() => setLedgerPage((value) => value - 1)}>← Назад</button><button className="button button-secondary" disabled={!ledger || ledgerPage * ledger.pageSize >= ledger.totalCount} onClick={() => setLedgerPage((value) => value + 1)}>Далі →</button></div></div>
      </section>
    </section>
  );
}

function Transfer({
  accounts,
  session,
  onSuccess,
  onError,
}: {
  accounts: Account[];
  session: Session;
  onSuccess: () => Promise<void>;
  onError: (message: string) => void;
}) {
  const availableAccounts = accounts.filter((account) => account.status === "Active");
  const [fromAccountId, setFromAccountId] = useState(availableAccounts[0]?.id ?? "");
  const [toIban, setToIban] = useState("");
  const [amount, setAmount] = useState("");
  const [description, setDescription] = useState("");
  const [submitting, setSubmitting] = useState(false);
  const [categories, setCategories] = useState<TransactionCategory[]>([]);
  const [categoryCode, setCategoryCode] = useState("");
  const selected = availableAccounts.find((account) => account.id === fromAccountId);

  useEffect(() => {
    api.getCategories(session)
      .then(setCategories)
      .catch((reason: unknown) => onError(errorText(reason, "Не вдалося завантажити категорії.")));
  }, [session]);

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    onError("");
    setSubmitting(true);
    try {
      await api.createTransfer(session, {
        fromAccountId,
        toIban: toIban.trim().replace(/\s/g, ""),
        amount: Number(amount),
        ...(description.trim() ? { description: description.trim() } : {}),
        ...(categoryCode ? { categoryCode } : {}),
      });
      setToIban("");
      setAmount("");
      setDescription("");
      await onSuccess();
    } catch (reason) {
      onError(errorText(reason, "Не вдалося виконати переказ."));
    } finally {
      setSubmitting(false);
    }
  }

  return (
    <div className="transfer-layout">
      <section className="panel transfer-panel">
        <div className="panel-heading"><p className="eyebrow">ВНУТРІШНІЙ ПЕРЕКАЗ</p><h2>Новий переказ</h2><p>Кошти зараховуються отримувачу після підтвердження операції.</p></div>
        {availableAccounts.length === 0 ? <EmptyState title="Немає активного рахунку" description="Відкрийте рахунок, щоб здійснювати перекази." /> : (
          <form className="form-stack transfer-form" onSubmit={submit}>
            <label>З рахунку<select required value={fromAccountId} onChange={(event) => setFromAccountId(event.target.value)}>{availableAccounts.map((account) => <option value={account.id} key={account.id}>{account.iban} · {formatMoney(account.availableBalance, account.currency)}</option>)}</select></label>
            <label>IBAN отримувача<input required value={toIban} onChange={(event) => setToIban(event.target.value)} placeholder="UA00 0000 0000 0000 0000 0000 000" autoComplete="off" /></label>
            <div className="form-row">
              <label>Сума<input required type="number" min="0.01" step="0.01" max={selected?.availableBalance} value={amount} onChange={(event) => setAmount(event.target.value)} placeholder="0.00" /></label>
              <label>Валюта<select value={selected?.currency ?? "UAH"} disabled><option>{selected?.currency ?? "UAH"}</option></select></label>
            </div>
            <label>Категорія витрат<select value={categoryCode} onChange={(event) => setCategoryCode(event.target.value)}><option value="">Автоматично визначити</option>{categories.map((category) => <option value={category.code} key={category.id}>{category.name}</option>)}</select></label>
            <label>Призначення платежу <span className="optional">(необов’язково)</span><input maxLength={250} value={description} onChange={(event) => setDescription(event.target.value)} placeholder="Наприклад, оплата рахунку" /></label>
            <div className="transfer-available"><span>Доступно для переказу</span><strong>{selected ? formatMoney(selected.availableBalance, selected.currency) : "—"}</strong></div>
            <button className="button button-primary button-wide" disabled={submitting || !selected}>{submitting ? "Виконуємо переказ…" : "Підтвердити переказ"} {!submitting && <span>→</span>}</button>
          </form>
        )}
      </section>
      <aside className="transfer-info">
        <div className="info-icon">i</div><h3>Перед підтвердженням</h3>
        <ul><li>Переконайтеся, що IBAN отримувача введено правильно.</li><li>Переказ можливий між активними рахунками в одній валюті.</li><li>Операції перевіряють одноразовий і денний ліміти.</li><li>Для переказу третій особі понад 10 000 може стягуватися комісія 0,5% (до 100).</li></ul>
        <div className="info-note">Кожен запит переказу захищено унікальним ключем ідемпотентності. Категорія використовується в аналітиці витрат.</div>
      </aside>
      <TransferTemplates
        accounts={availableAccounts}
        categories={categories}
        session={session}
        onError={onError}
        onNotice={onSuccess}
      />
    </div>
  );
}

function TransferTemplates({
  accounts,
  categories,
  session,
  onError,
  onNotice,
}: {
  accounts: Account[];
  categories: TransactionCategory[];
  session: Session;
  onError: (message: string) => void;
  onNotice: () => Promise<void>;
}) {
  const [templates, setTemplates] = useState<PaymentTemplate[]>([]);
  const [fromAccountId, setFromAccountId] = useState(accounts[0]?.id ?? "");
  const [name, setName] = useState("");
  const [recipientIban, setRecipientIban] = useState("");
  const [defaultAmount, setDefaultAmount] = useState("");
  const [description, setDescription] = useState("");
  const [categoryCode, setCategoryCode] = useState("");
  const [busy, setBusy] = useState(false);

  async function loadTemplates() {
    try {
      setTemplates(await api.getTemplates(session));
    } catch (reason) {
      onError(errorText(reason, "Не вдалося завантажити шаблони."));
    }
  }

  useEffect(() => {
    void loadTemplates();
  }, [session]);

  async function saveTemplate(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setBusy(true);
    onError("");
    try {
      await api.createTemplate(session, {
        name: name.trim(),
        toIban: recipientIban.trim().replace(/\s/g, ""),
        ...(defaultAmount ? { defaultAmount: Number(defaultAmount) } : {}),
        ...(description.trim() ? { description: description.trim() } : {}),
        ...(categoryCode ? { categoryCode } : {}),
      });
      setName("");
      setRecipientIban("");
      setDefaultAmount("");
      setDescription("");
      setCategoryCode("");
      await loadTemplates();
    } catch (reason) {
      onError(errorText(reason, "Не вдалося зберегти шаблон."));
    } finally {
      setBusy(false);
    }
  }

  async function executeTemplate(template: PaymentTemplate) {
    if (!fromAccountId) return;
    setBusy(true);
    onError("");
    try {
      await api.executeTemplate(session, template.id, {
        fromAccountId,
        ...(template.defaultAmount !== null ? { amount: template.defaultAmount } : {}),
      });
      await onNotice();
    } catch (reason) {
      onError(errorText(reason, "Не вдалося виконати платіж за шаблоном."));
    } finally {
      setBusy(false);
    }
  }

  async function removeTemplate(template: PaymentTemplate) {
    setBusy(true);
    onError("");
    try {
      await api.deleteTemplate(session, template.id);
      setTemplates((current) => current.filter((item) => item.id !== template.id));
    } catch (reason) {
      onError(errorText(reason, "Не вдалося видалити шаблон."));
    } finally {
      setBusy(false);
    }
  }

  return (
    <section className="panel template-panel">
      <div className="section-heading panel-heading"><div><h2>Шаблони платежів <span className="count-badge">{templates.length}</span></h2><p>Збережіть реквізити отримувача для повторних переказів.</p></div><label className="filter-label">Рахунок списання<select value={fromAccountId} onChange={(event) => setFromAccountId(event.target.value)}>{accounts.map((account) => <option value={account.id} key={account.id}>{account.iban} · {account.currency}</option>)}</select></label></div>
      {templates.length > 0 && <div className="table-scroll"><table><thead><tr><th>Шаблон / IBAN</th><th>Сума</th><th>Дії</th></tr></thead><tbody>
        {templates.map((template) => <tr key={template.id}><td><strong>{template.name}</strong><small className="table-secondary">{template.toIban} · {template.categoryCode ?? "Без категорії"}</small></td><td>{template.defaultAmount === null ? "—" : template.defaultAmount.toFixed(2)}</td><td><button className="text-button" disabled={busy || accounts.length === 0} onClick={() => void executeTemplate(template)}>Виконати</button>{" "}<button className="text-button danger-text" disabled={busy} onClick={() => void removeTemplate(template)}>Видалити</button></td></tr>)}
      </tbody></table></div>}
      <form className="open-account-form template-form" onSubmit={saveTemplate}>
        <input aria-label="Назва шаблону" required maxLength={100} placeholder="Назва" value={name} onChange={(event) => setName(event.target.value)} />
        <input aria-label="IBAN для шаблону" required placeholder="IBAN отримувача" value={recipientIban} onChange={(event) => setRecipientIban(event.target.value)} />
        <input aria-label="Сума шаблону" type="number" min="0.01" step="0.01" placeholder="Сума (опційно)" value={defaultAmount} onChange={(event) => setDefaultAmount(event.target.value)} />
        <input aria-label="Опис шаблону" maxLength={250} placeholder="Опис (опційно)" value={description} onChange={(event) => setDescription(event.target.value)} />
        <select aria-label="Категорія шаблону" value={categoryCode} onChange={(event) => setCategoryCode(event.target.value)}><option value="">Без категорії</option>{categories.map((category) => <option key={category.id} value={category.code}>{category.name}</option>)}</select>
        <button className="button button-secondary" disabled={busy}>Зберегти шаблон</button>
      </form>
    </section>
  );
}

function History({
  accounts,
  session,
  onError,
}: {
  accounts: Account[];
  session: Session;
  onError: (message: string) => void;
}) {
  const [accountId, setAccountId] = useState("");
  const [page, setPage] = useState(1);
  const [result, setResult] = useState<TransactionPage | null>(null);
  const [loading, setLoading] = useState(true);
  const [selectedTransaction, setSelectedTransaction] = useState<Transaction | null>(null);

  useEffect(() => {
    let active = true;
    setLoading(true);
    api.getTransactions(session, accountId || null, page)
      .then((value) => { if (active) setResult(value); })
      .catch((reason: unknown) => { if (active) onError(errorText(reason, "Не вдалося завантажити історію.")); })
      .finally(() => { if (active) setLoading(false); });
    return () => { active = false; };
  }, [accountId, page, session, onError]);

  const pageCount = Math.max(1, Math.ceil((result?.totalCount ?? 0) / (result?.pageSize ?? 10)));

  async function showTransaction(transactionId: string) {
    onError("");
    try {
      setSelectedTransaction(await api.getTransaction(session, transactionId));
    } catch (reason) {
      onError(errorText(reason, "Не вдалося завантажити деталі транзакції."));
    }
  }

  return (
    <section className="panel">
      <div className="section-heading panel-heading">
        <div><h2>Операції</h2><p>Показано {result?.items.length ?? 0} з {result?.totalCount ?? 0} операцій</p></div>
        <label className="filter-label">Рахунок<select value={accountId} onChange={(event) => { setAccountId(event.target.value); setPage(1); }}><option value="">Усі рахунки</option>{accounts.map((account) => <option value={account.id} key={account.id}>{account.iban} · {account.currency}</option>)}</select></label>
      </div>
      {loading ? <div className="loading-panel"><span className="spinner" /> Завантажуємо історію…</div> : !result?.items.length ? <EmptyState title="Операцій поки немає" description="Історія переказів з’явиться після першої операції." /> : (
        <>
          <div className="table-scroll"><table><thead><tr><th>Операція</th><th>Дата</th><th>IBAN отримувача</th><th>Сума</th><th>Статус</th></tr></thead><tbody>
            {result.items.map((tx) => {
              const outgoing = accounts.some((account) => account.id === tx.fromAccountId);
              return <tr key={tx.id}><td><button className="text-button" onClick={() => void showTransaction(tx.id)}>{tx.description || "Внутрішній переказ"}</button><small className="table-secondary">{outgoing ? "Відправлено" : "Отримано"}</small></td><td>{formatDate(tx.createdAtUtc)}</td><td>{tx.toIban}</td><td className={outgoing ? "amount-out" : "amount-in"}>{outgoing ? "−" : "+"}{formatMoney(tx.amount, tx.currency)}</td><td><span className={`status-pill status-${tx.status.toLowerCase()}`}>{transactionStatus(tx.status)}</span></td></tr>;
            })}
          </tbody></table></div>
          {selectedTransaction && <div className="transaction-detail"><div><strong>Деталі операції</strong><button className="text-button" onClick={() => setSelectedTransaction(null)}>Закрити</button></div><p>ID: {selectedTransaction.id}</p><p>Категорія: {selectedTransaction.categoryCode ?? "—"} · Комісія: {formatMoney(selectedTransaction.feeAmount ?? 0, selectedTransaction.currency)}</p><p>Відправник: {selectedTransaction.fromAccountId} · Отримувач: {selectedTransaction.toAccountId}</p><p>Статус: {transactionStatus(selectedTransaction.status)}</p></div>}
          <div className="pagination"><span>Сторінка {result.page} із {pageCount}</span><div><button className="button button-secondary" disabled={page <= 1} onClick={() => setPage((current) => current - 1)}>← Назад</button><button className="button button-secondary" disabled={page >= pageCount} onClick={() => setPage((current) => current + 1)}>Далі →</button></div></div>
        </>
      )}
    </section>
  );
}

function AdminClients({
  session,
  onError,
  onNotice,
}: {
  session: Session;
  onError: (message: string) => void;
  onNotice: (message: string) => void;
}) {
  const [clients, setClients] = useState<Client[]>([]);
  const [loading, setLoading] = useState(true);
  const [pendingId, setPendingId] = useState("");
  const [filter, setFilter] = useState("");
  const [historyFor, setHistoryFor] = useState<Client | null>(null);
  const [statusHistory, setStatusHistory] = useState<ClientStatusHistory[]>([]);

  async function loadClients() {
    setLoading(true);
    onError("");
    try {
      setClients(await api.getClients(session));
    } catch (reason) {
      onError(errorText(reason, "Не вдалося завантажити список клієнтів."));
    } finally {
      setLoading(false);
    }
  }

  useEffect(() => {
    void loadClients();
  }, [session]);

  async function changeStatus(client: Client) {
    const status: ClientStatus = client.status === "Active" ? "Blocked" : "Active";
    const reason = window.prompt(
      status === "Blocked" ? "Вкажіть причину блокування:" : "Нотатка до розблокування (необов’язково):",
    )?.trim() ?? "";
    if (status === "Blocked" && !reason) return;
    setPendingId(client.id);
    onError("");
    try {
      const updated = await api.updateClientStatus(session, client.id, status, reason);
      setClients((current) => current.map((item) => item.id === updated.id ? updated : item));
      onNotice(`Статус клієнта змінено на «${updated.status}».`);
    } catch (reason) {
      onError(errorText(reason, "Не вдалося змінити статус клієнта."));
    } finally {
      setPendingId("");
    }
  }

  async function showStatusHistory(client: Client) {
    setHistoryFor(client);
    onError("");
    try {
      setStatusHistory(await api.getStatusHistory(session, client.id));
    } catch (reason) {
      onError(errorText(reason, "Не вдалося завантажити аудит статусу."));
    }
  }

  const visibleClients = useMemo(() => {
    const query = filter.trim().toLocaleLowerCase("uk-UA");
    return clients.filter((item) => !query || `${item.fullName} ${item.email} ${item.taxId}`.toLocaleLowerCase("uk-UA").includes(query));
  }, [clients, filter]);

  return (
    <section className="panel">
      <div className="section-heading panel-heading"><div><h2>Клієнти <span className="count-badge">{clients.length}</span></h2><p>Адміністрування доступу користувачів</p></div><label className="search-label"><span>⌕</span><input aria-label="Пошук клієнта" value={filter} onChange={(event) => setFilter(event.target.value)} placeholder="Ім’я, email або ІПН" /></label></div>
      {loading ? <div className="loading-panel"><span className="spinner" /> Завантажуємо список…</div> : <div className="table-scroll"><table><thead><tr><th>Клієнт</th><th>Email</th><th>Роль / KYC</th><th>Статус</th><th>Дія</th></tr></thead><tbody>
        {visibleClients.map((item) => <tr key={item.id}><td><strong>{item.fullName}</strong><small className="table-secondary">ІПН: {item.taxId}</small></td><td>{item.email}</td><td>{item.role === "Admin" ? "Адміністратор" : "Клієнт"}<small className="table-secondary">KYC: {item.kycStatus ?? "Невідомо"}</small></td><td><span className={`status-pill status-${item.status.toLowerCase()}`}>{item.status === "Active" ? "Активний" : "Заблокований"}</span></td><td><button className={`text-button ${item.status === "Active" ? "danger-text" : ""}`} disabled={pendingId === item.id} onClick={() => changeStatus(item)}>{pendingId === item.id ? "Зачекайте…" : item.status === "Active" ? "Заблокувати" : "Розблокувати"}</button>{" "}<button className="text-button" onClick={() => void showStatusHistory(item)}>Аудит</button></td></tr>)}
      </tbody></table>{visibleClients.length === 0 && <p className="empty-inline">За цим запитом клієнтів не знайдено.</p>}</div>}
      {historyFor && <section className="history-detail"><h3>Історія статусу: {historyFor.fullName}</h3>{statusHistory.length === 0 ? <p className="empty-inline">Записів аудиту немає.</p> : <ul>{statusHistory.map((entry) => <li key={entry.id}><strong>{entry.previousStatus} → {entry.newStatus}</strong> · {formatDate(entry.changedAtUtc)}{entry.reason && ` · ${entry.reason}`}</li>)}</ul>}</section>}
      <AdminKycReview session={session} onError={onError} onNotice={onNotice} />
    </section>
  );
}

function AdminKycReview({
  session,
  onError,
  onNotice,
}: {
  session: Session;
  onError: (message: string) => void;
  onNotice: (message: string) => void;
}) {
  const [documents, setDocuments] = useState<KycDocument[]>([]);
  const [loading, setLoading] = useState(true);
  const [pendingId, setPendingId] = useState("");

  async function loadPending() {
    setLoading(true);
    try {
      setDocuments(await api.getPendingKyc(session));
    } catch (reason) {
      onError(errorText(reason, "Не вдалося завантажити KYC-заявки."));
    } finally {
      setLoading(false);
    }
  }

  useEffect(() => {
    void loadPending();
  }, [session]);

  async function review(document: KycDocument, approved: boolean) {
    const note = window.prompt(approved ? "Нотатка до схвалення (необов’язково):" : "Причина відхилення:") ?? "";
    if (!approved && !note.trim()) return;
    setPendingId(document.id);
    onError("");
    try {
      await api.reviewKyc(session, document.id, approved, note.trim());
      await loadPending();
      onNotice(approved ? "KYC-документ схвалено." : "KYC-документ відхилено.");
    } catch (reason) {
      onError(errorText(reason, "Не вдалося розглянути KYC-заявку."));
    } finally {
      setPendingId("");
    }
  }

  return (
    <section className="admin-kyc">
      <div className="panel-heading"><h2>Перевірка KYC <span className="count-badge">{documents.length}</span></h2><p>Заявки очікують рішення адміністратора.</p></div>
      {loading ? <div className="loading-panel"><span className="spinner" /> Завантажуємо заявки…</div> : documents.length === 0 ? <p className="empty-inline">Немає заявок на перевірку.</p> : <div className="table-scroll"><table><thead><tr><th>Клієнт</th><th>Документ</th><th>Номер</th><th>Надано</th><th>Рішення</th></tr></thead><tbody>
        {documents.map((document) => <tr key={document.id}><td>{document.clientId}</td><td>{document.documentType}</td><td>{document.documentNumber}</td><td>{formatDate(document.submittedAtUtc)}</td><td><button className="text-button" disabled={pendingId === document.id} onClick={() => void review(document, true)}>Схвалити</button>{" "}<button className="text-button danger-text" disabled={pendingId === document.id} onClick={() => void review(document, false)}>Відхилити</button></td></tr>)}
      </tbody></table></div>}
    </section>
  );
}

function Analytics({
  accounts,
  session,
  onError,
}: {
  accounts: Account[];
  session: Session;
  onError: (message: string) => void;
}) {
  const [accountId, setAccountId] = useState(accounts[0]?.id ?? "");
  const [periodMonths, setPeriodMonths] = useState(12);
  const [data, setData] = useState<AccountAggregates | null>(null);
  const [loading, setLoading] = useState(false);
  const account = accounts.find((item) => item.id === accountId);

  useEffect(() => {
    if (!accountId) {
      setData(null);
      return;
    }
    let active = true;
    setLoading(true);
    api.getAggregates(session, accountId, periodMonths)
      .then((result) => { if (active) setData(result); })
      .catch((reason: unknown) => { if (active) onError(errorText(reason, "Не вдалося завантажити аналітику.")); })
      .finally(() => { if (active) setLoading(false); });
    return () => { active = false; };
  }, [accountId, periodMonths, session]);

  if (accounts.length === 0) {
    return <EmptyState title="Немає рахунку для аналітики" description="Відкрийте рахунок, щоб переглядати фінансові агрегати." />;
  }

  return (
    <section className="panel">
      <div className="section-heading panel-heading">
        <div><h2>Фінансова аналітика</h2><p>SQL-агрегати за вибраний період; показники не є прогнозом.</p></div>
        <div className="analytics-filters">
          <label className="filter-label">Рахунок<select value={accountId} onChange={(event) => setAccountId(event.target.value)}>{accounts.map((item) => <option value={item.id} key={item.id}>{item.iban} · {item.currency}</option>)}</select></label>
          <label className="filter-label">Період<select value={periodMonths} onChange={(event) => setPeriodMonths(Number(event.target.value))}>{[1, 3, 6, 12, 24].map((month) => <option value={month} key={month}>{month} міс.</option>)}</select></label>
        </div>
      </div>
      {loading ? <div className="loading-panel"><span className="spinner" /> Обчислюємо агрегати…</div> : data && account ? <>
        <div className="aggregate-grid">
          <AggregateCard title="Доходи" value={data.totalIncome} currency={account.currency} />
          <AggregateCard title="Витрати" value={data.totalExpense} currency={account.currency} />
          <AggregateCard title="Комісії" value={data.totalFees} currency={account.currency} />
          <AggregateCard title="Середній оборот / місяць" value={data.averageMonthlyTurnover} currency={account.currency} />
        </div>
        <div className="aggregate-summary"><span>Виконано: <strong>{data.completedTransactionCount}</strong></span><span>Відхилено: <strong>{data.failedTransactionCount}</strong></span><span>Період: {formatDate(data.fromUtc)} — {formatDate(data.toUtc)}</span></div>
        <div className="panel-heading"><h2>Витрати за категоріями</h2></div>
        {data.categoryBreakdown.length === 0 ? <p className="empty-inline">Категоризованих витрат за цей період немає.</p> : <div className="table-scroll"><table><thead><tr><th>Категорія</th><th>Операцій</th><th>Сума</th></tr></thead><tbody>
          {data.categoryBreakdown.map((item) => <tr key={item.categoryCode}><td>{item.categoryName}<small className="table-secondary">{item.categoryCode}</small></td><td>{item.transactionCount}</td><td>{formatMoney(item.totalAmount, account.currency)}</td></tr>)}
        </tbody></table></div>}
      </> : <p className="empty-inline">Немає агрегатів для вибраного рахунку.</p>}
    </section>
  );
}

function AggregateCard({ title, value, currency }: { title: string; value: number; currency: Currency }) {
  return <article className="balance-card"><div className="balance-card-top">{title}</div><strong>{formatMoney(value, currency)}</strong></article>;
}

function Notifications({
  session,
  onError,
  onNotice,
}: {
  session: Session;
  onError: (message: string) => void;
  onNotice: (message: string) => void;
}) {
  const [result, setResult] = useState<NotificationPage | null>(null);
  const [preferences, setPreferences] = useState<NotificationPreferences | null>(null);
  const [unreadOnly, setUnreadOnly] = useState(false);
  const [page, setPage] = useState(1);
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);

  useEffect(() => {
    let active = true;
    setLoading(true);
    Promise.all([
      api.getNotifications(session, unreadOnly, page),
      api.getNotificationPreferences(session),
    ])
      .then(([notifications, settings]) => {
        if (!active) return;
        setResult(notifications);
        setPreferences(settings);
      })
      .catch((reason: unknown) => {
        if (active) onError(errorText(reason, "Не вдалося завантажити сповіщення."));
      })
      .finally(() => { if (active) setLoading(false); });
    return () => { active = false; };
  }, [session, unreadOnly, page]);

  async function markRead(id: string) {
    onError("");
    try {
      await api.markNotificationRead(session, id);
      setResult((current) => current && ({
        ...current,
        items: current.items.map((item) => item.id === id ? { ...item, readAtUtc: new Date().toISOString() } : item),
      }));
    } catch (reason) {
      onError(errorText(reason, "Не вдалося позначити сповіщення прочитаним."));
    }
  }

  async function savePreferences(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!preferences) return;
    setSaving(true);
    onError("");
    try {
      const { clientId: _clientId, updatedAtUtc: _updatedAtUtc, ...input } = preferences;
      setPreferences(await api.updateNotificationPreferences(session, input));
      onNotice("Налаштування сповіщень збережено.");
    } catch (reason) {
      onError(errorText(reason, "Не вдалося зберегти налаштування сповіщень."));
    } finally {
      setSaving(false);
    }
  }

  const pageCount = Math.max(1, Math.ceil((result?.totalCount ?? 0) / (result?.pageSize ?? 10)));
  return (
    <div className="settings-layout">
      <section className="panel">
        <div className="section-heading panel-heading"><div><h2>Вхідні сповіщення</h2><p>{result?.totalCount ?? 0} повідомлень</p></div><label className="filter-label"><input type="checkbox" checked={unreadOnly} onChange={(event) => { setUnreadOnly(event.target.checked); setPage(1); }} />Тільки непрочитані</label></div>
        {loading ? <div className="loading-panel"><span className="spinner" /> Завантажуємо…</div> : !result?.items.length ? <EmptyState title="Сповіщень немає" description="Нові повідомлення з'являться після подій у системі." /> : <div className="notification-list">
          {result.items.map((item) => <article className={`notification-item ${item.readAtUtc ? "notification-read" : ""}`} key={item.id}><div className="notification-copy"><div><strong>{item.subject || item.eventType}</strong><span className="status-pill">{item.channel} · {item.status}</span></div><p>{item.body}</p><small>{formatDate(item.createdAtUtc)} · {item.eventType}</small></div>{!item.readAtUtc && <button className="text-button" onClick={() => void markRead(item.id)}>Позначити прочитаним</button>}</article>)}
          <div className="pagination"><span>Сторінка {result.page} із {pageCount}</span><div><button className="button button-secondary" disabled={page <= 1} onClick={() => setPage((value) => value - 1)}>← Назад</button><button className="button button-secondary" disabled={page >= pageCount} onClick={() => setPage((value) => value + 1)}>Далі →</button></div></div>
        </div>}
      </section>
      <section className="panel preferences-panel">
        <div className="panel-heading"><h2>Канали сповіщень</h2><p>Канали Email, SMS, Push та Inbox; поріг стосується суми операції.</p></div>
        {!preferences ? <p className="empty-inline">Налаштування недоступні.</p> : <form className="form-stack detail-form" onSubmit={savePreferences}>
          {([
            ["emailEnabled", "Email"],
            ["smsEnabled", "SMS"],
            ["pushEnabled", "Push"],
            ["inAppEnabled", "Вхідні сповіщення"],
          ] as const).map(([field, label]) => <label className="check-label" key={field}><input type="checkbox" checked={preferences[field]} onChange={(event) => setPreferences((current) => current && ({ ...current, [field]: event.target.checked }))} />{label}</label>)}
          <label>Мінімальна сума для сповіщення<input type="number" min="0" step="0.01" required value={preferences.minAmountThreshold} onChange={(event) => setPreferences((current) => current && ({ ...current, minAmountThreshold: Number(event.target.value) }))} /></label>
          <button className="button button-primary" disabled={saving}>{saving ? "Збереження…" : "Зберегти налаштування"}</button>
        </form>}
      </section>
    </div>
  );
}

function ProfileSecurity({
  client,
  session,
  onError,
  onNotice,
  onSignOut,
}: {
  client: Client | null;
  session: Session;
  onError: (message: string) => void;
  onNotice: (message: string) => void;
  onSignOut: (revokeAll?: boolean) => Promise<void>;
}) {
  const [documents, setDocuments] = useState<KycDocument[]>([]);
  const [sessions, setSessions] = useState<ClientSession[]>([]);
  const [documentType, setDocumentType] = useState("Passport");
  const [documentNumber, setDocumentNumber] = useState("");
  const [busy, setBusy] = useState(false);

  async function loadProfileSecurity() {
    try {
      const [kyc, activeSessions] = await Promise.all([
        api.getKycDocuments(session),
        api.getSessions(session),
      ]);
      setDocuments(kyc);
      setSessions(activeSessions);
    } catch (reason) {
      onError(errorText(reason, "Не вдалося завантажити профіль безпеки."));
    }
  }

  useEffect(() => {
    void loadProfileSecurity();
  }, [session]);

  async function submitKyc(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setBusy(true);
    onError("");
    try {
      await api.submitKyc(session, { documentType, documentNumber: documentNumber.trim() });
      setDocumentNumber("");
      await loadProfileSecurity();
      onNotice("Документ KYC надіслано на перевірку.");
    } catch (reason) {
      onError(errorText(reason, "Не вдалося подати KYC-документ."));
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="settings-layout">
      <section className="panel">
        <div className="panel-heading"><h2>Профіль</h2><p>Інформація про власника поточної сесії.</p></div>
        <dl className="profile-facts"><div><dt>Ім'я</dt><dd>{client?.fullName ?? "—"}</dd></div><div><dt>Email</dt><dd>{client?.email ?? "—"}</dd></div><div><dt>Роль</dt><dd>{session.role === "Admin" ? "Адміністратор" : "Клієнт"}</dd></div><div><dt>KYC-статус</dt><dd>{client?.kycStatus ?? "Unverified"}</dd></div></dl>
        <div className="panel-heading"><h2>Перевірка особи</h2><p>Документи надсилаються через захищений API. Не додавайте скан-копії до вебформи.</p></div>
        {documents.length > 0 && <div className="table-scroll"><table><thead><tr><th>Тип документа</th><th>Номер</th><th>Статус</th><th>Подано</th><th>Примітка</th></tr></thead><tbody>
          {documents.map((document) => <tr key={document.id}><td>{document.documentType}</td><td>{document.documentNumber}</td><td>{document.status}</td><td>{formatDate(document.submittedAtUtc)}</td><td>{document.reviewNote ?? "—"}</td></tr>)}
        </tbody></table></div>}
        <form className="open-account-form kyc-form" onSubmit={submitKyc}>
          <select aria-label="Тип документа" value={documentType} onChange={(event) => setDocumentType(event.target.value)}><option value="Passport">Паспорт</option><option value="IdCard">ID-картка</option><option value="DriverLicense">Посвідчення водія</option></select>
          <input aria-label="Номер документа" required maxLength={100} value={documentNumber} onChange={(event) => setDocumentNumber(event.target.value)} placeholder="Номер документа" />
          <button className="button button-primary" disabled={busy}>Подати на перевірку</button>
        </form>
      </section>
      <section className="panel">
        <div className="panel-heading"><h2>Сесії пристроїв</h2><p>Refresh-токен оновлюється автоматично, поки активна сесія.</p></div>
        <div className="table-scroll"><table><thead><tr><th>Створено</th><th>Дійсна до</th><th>Стан</th></tr></thead><tbody>
          {sessions.map((item) => <tr key={item.id}><td>{formatDate(item.createdAtUtc)}</td><td>{formatDate(item.expiresAtUtc)}</td><td>{item.isActive ? "Активна" : `Відкликана${item.revokedAtUtc ? ` · ${formatDate(item.revokedAtUtc)}` : ""}`}</td></tr>)}
        </tbody></table></div>
        <p className="info-note">API перелічує сесії, але не надає окремої операції відкликання за ID без refresh-токена. Можна завершити цю сесію або відкликати всі сесії.</p>
        <div className="session-actions"><button className="button button-secondary" onClick={() => void onSignOut()}>Вийти з цього пристрою</button><button className="button button-secondary danger-text" onClick={() => void onSignOut(true)}>Вийти з усіх пристроїв</button></div>
      </section>
    </div>
  );
}

function HealthIndicator() {
  const [status, setStatus] = useState<"loading" | "healthy" | "unhealthy">("loading");

  useEffect(() => {
    let active = true;
    async function check() {
      try {
        const health = await api.getHealth("/health");
        if (active) setStatus(health.status.toLowerCase() === "healthy" ? "healthy" : "unhealthy");
      } catch {
        if (active) setStatus("unhealthy");
      }
    }
    void check();
    const timer = window.setInterval(() => void check(), 30_000);
    return () => {
      active = false;
      window.clearInterval(timer);
    };
  }, []);

  return <span className={`live-status health-${status}`}><span />{status === "loading" ? "Перевірка…" : status === "healthy" ? "Система працює" : "Проблеми зі зв'язком"}</span>;
}

function HealthDashboard() {
  const [health, setHealth] = useState<Array<{ path: string; name: string; data: HealthCheck | null; error: string }>>([]);
  const [loading, setLoading] = useState(true);
  const routes = [
    { path: "/health", name: "Gateway / загальний" },
    { path: "/health/clients", name: "Client Service" },
    { path: "/health/accounts", name: "Account Service" },
    { path: "/health/transactions", name: "Transaction Service" },
    { path: "/health/notifications", name: "Notification Service" },
  ];

  async function loadHealth() {
    setLoading(true);
    const results = await Promise.all(routes.map(async (route) => {
      try {
        return { ...route, data: await api.getHealth(route.path), error: "" };
      } catch (reason) {
        return { ...route, data: null, error: errorText(reason, "Маршрут недоступний") };
      }
    }));
    setHealth(results);
    setLoading(false);
  }

  useEffect(() => {
    void loadHealth();
  }, []);

  return (
    <section className="panel">
      <div className="section-heading panel-heading"><div><h2>Публічні health-check</h2><p>Доступність перевіряється через API Gateway; недоступний маршрут може означати, що запущено іншу топологію.</p></div><button className="button button-secondary" onClick={() => void loadHealth()} disabled={loading}>Оновити</button></div>
      {loading ? <div className="loading-panel"><span className="spinner" /> Перевіряємо стан…</div> : <div className="health-grid">
        {health.map((item) => <article className="health-card" key={item.path}><div className="section-heading"><h3>{item.name}</h3><span className={`status-pill ${item.data?.status.toLowerCase() === "healthy" ? "" : "status-failed"}`}>{item.data?.status ?? "Недоступний"}</span></div><small>{item.path}</small>{item.data?.service && <p>Service: {item.data.service}</p>}{item.data?.timestampUtc && <p>Перевірено: {formatDate(item.data.timestampUtc)}</p>}{item.data?.checks && <ul>{Object.entries(item.data.checks).map(([key, value]) => <li key={key}>{key}: {value}</li>)}</ul>}{item.error && <p className="health-error">{item.error}</p>}</article>)}
      </div>}
      <p className="info-note">`/metrics` навмисно заблоковано на публічному gateway. Prometheus збирає метрики напряму з внутрішньої мережі; UI не показує й не проксіює scrape-дані.</p>
    </section>
  );
}

function EmptyState({
  title,
  description,
  action,
  onClick,
}: {
  title: string;
  description: string;
  action?: string;
  onClick?: () => void;
}) {
  return <div className="empty-state"><span className="empty-icon">○</span><h3>{title}</h3><p>{description}</p>{action && onClick && <button className="button button-primary" onClick={onClick}>{action}</button>}</div>;
}

function currencyLabel(currency: Currency): string {
  const labels: Record<Currency, string> = { UAH: "Українська гривня", USD: "Долар США", EUR: "Євро" };
  return labels[currency];
}

function transactionStatus(status: string): string {
  const labels: Record<string, string> = { Completed: "Виконано", Pending: "В обробці", Failed: "Відхилено" };
  return labels[status] ?? status;
}

function accountStatus(status: Account["status"]): string {
  const labels: Record<Account["status"], string> = {
    Active: "Активний",
    Frozen: "Заморожений",
    Closed: "Закритий",
  };
  return labels[status];
}
