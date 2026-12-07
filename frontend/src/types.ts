export type UserRole = "Client" | "Admin";
export type AccountStatus = "Active" | "Frozen" | "Closed";
export type Currency = "UAH" | "USD" | "EUR";
export type ClientStatus = "Active" | "Blocked";

export interface AuthResponse {
  accessToken: string;
  expiresInSeconds: number;
  clientId: string;
  role: UserRole;
  refreshToken?: string;
  refreshTokenExpiresInSeconds?: number;
}

export interface Session extends AuthResponse {
  expiresAt: number;
  refreshTokenExpiresAt?: number;
}

export interface Client {
  id: string;
  fullName: string;
  email: string;
  phone: string;
  birthDate: string;
  taxId: string;
  role: UserRole;
  status: ClientStatus;
  kycStatus?: "Unverified" | "Pending" | "Verified" | "Rejected" | string;
  createdAtUtc: string;
}

export interface Account {
  id: string;
  clientId: string;
  iban: string;
  currency: Currency;
  balance: number;
  blockedAmount: number;
  availableBalance: number;
  status: AccountStatus;
  accountType?: "Checking" | "Savings" | string;
  frozenReason?: string | null;
  openedAtUtc: string;
  closedAtUtc?: string | null;
}

export interface Transaction {
  id: string;
  fromAccountId: string;
  toAccountId: string;
  toIban: string;
  amount: number;
  feeAmount?: number;
  currency: Currency;
  status: "Pending" | "Completed" | "Failed";
  type: string;
  categoryCode?: string | null;
  description: string | null;
  idempotencyKey: string | null;
  createdAtUtc: string;
}

export interface TransactionPage {
  items: Transaction[];
  page: number;
  pageSize: number;
  totalCount: number;
}

export interface ClientSession {
  id: string;
  createdAtUtc: string;
  expiresAtUtc: string;
  revokedAtUtc: string | null;
  isActive: boolean;
}

export interface KycDocument {
  id: string;
  clientId: string;
  documentType: "Passport" | "IdCard" | "DriverLicense" | string;
  documentNumber: string;
  status: string;
  submittedAtUtc: string;
  reviewedAtUtc: string | null;
  reviewedByClientId: string | null;
  reviewNote: string | null;
}

export interface ClientStatusHistory {
  id: string;
  clientId: string;
  previousStatus: string;
  newStatus: string;
  reason: string | null;
  changedByClientId: string;
  changedAtUtc: string;
}

export interface AccountLimits {
  accountId: string;
  singleTransferLimit: number;
  dailyTransferLimit: number;
  maxAllowedSingleLimit: number;
  maxAllowedDailyLimit: number;
  updatedAtUtc: string;
}

export interface AccountHold {
  id: string;
  accountId: string;
  amount: number;
  reason: string;
  status: string;
  createdAtUtc: string;
  expiresAtUtc: string | null;
  resolvedAtUtc: string | null;
}

export interface BalanceEntry {
  id: string;
  accountId: string;
  transactionId: string | null;
  entryType: string;
  amount: number;
  balanceAfter: number;
  createdAtUtc: string;
}

export interface BalanceLedgerPage {
  items: BalanceEntry[];
  page: number;
  pageSize: number;
  totalCount: number;
}

export interface TransactionCategory {
  id: string;
  code: string;
  name: string;
  isSystem: boolean;
}

export interface PaymentTemplate {
  id: string;
  name: string;
  toIban: string;
  defaultAmount: number | null;
  description: string | null;
  categoryCode: string | null;
  createdAtUtc: string;
}

export interface CategoryAggregate {
  categoryCode: string;
  categoryName: string;
  totalAmount: number;
  transactionCount: number;
}

export interface AccountAggregates {
  accountId: string;
  periodMonths: number;
  fromUtc: string;
  toUtc: string;
  totalIncome: number;
  totalExpense: number;
  totalFees: number;
  averageMonthlyTurnover: number;
  completedTransactionCount: number;
  failedTransactionCount: number;
  categoryBreakdown: CategoryAggregate[];
}

export interface NotificationItem {
  id: string;
  eventId: string;
  eventType: string;
  channel: string;
  subject: string;
  body: string;
  status: string;
  createdAtUtc: string;
  readAtUtc: string | null;
}

export interface NotificationPage {
  items: NotificationItem[];
  page: number;
  pageSize: number;
  totalCount: number;
}

export interface NotificationPreferences {
  clientId: string;
  emailEnabled: boolean;
  smsEnabled: boolean;
  pushEnabled: boolean;
  inAppEnabled: boolean;
  minAmountThreshold: number;
  updatedAtUtc: string;
}

export interface HealthCheck {
  status: string;
  service: string;
  timestampUtc: string;
  checks?: Record<string, string>;
}
