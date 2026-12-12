/** API shapes of the approvals module (times are ISO 8601 text, amounts decimal text). */

export type ListPage<T> = { items: T[]; total: number; next?: string | null };

export type RequestStatus = "pending" | "approved" | "rejected" | "recalled";
export type StepMode = "any" | "all";

/** A row of the requests list and of the inbox (its keys are the lists' column keys). */
export type RequestRow = {
  id: string;
  recordTitleEn: string;
  recordTitleAr: string;
  requestType: string;
  typeNameEn: string;
  typeNameAr: string;
  requestAmount: string | null;
  requestCurrency: string | null;
  requestStatus: RequestStatus;
  submittedByEn: string;
  submittedByAr: string;
  submittedAt: string;
  decidedAt: string | null;
  recordId: string;
  version: number;
  canRecall: boolean;
};

export type RequestTask = { id: string; userId: string; nameEn: string; nameAr: string; status: "open" | "approved" | "rejected" | "released"; decidedAt: string | null; decidedByNameEn: string | null; decidedByNameAr: string | null; comment: string | null };
export type RequestStep = { position: number; stepName: string; mode: StepMode; status: "waiting" | "active" | "approved" | "rejected" | "released"; tasks: RequestTask[] };
export type RequestEvent = { kind: string; actorNameEn: string | null; actorNameAr: string | null; onBehalfNameEn: string | null; onBehalfNameAr: string | null; stepPosition: number | null; comment: string | null; at: string };

export type ApprovalRequest = {
  id: string;
  recordType: string;
  typeNameEn: string;
  typeNameAr: string;
  recordId: string;
  recordTitleEn: string;
  recordTitleAr: string;
  recordRoute: string | null;
  amount: string | null;
  currency: string | null;
  exchangeRate: string | null;
  baseAmount: string | null;
  baseCurrency: string | null;
  status: RequestStatus;
  ruleId: string | null;
  ruleName: string;
  submittedBy: string;
  submittedByNameEn: string;
  submittedByNameAr: string;
  submittedAt: string;
  decidedAt: string | null;
  submitComment: string | null;
  decisionComment: string | null;
  currentPosition: number | null;
  steps: RequestStep[];
  events: RequestEvent[];
  canDecide: boolean;
  canRecall: boolean;
  updatedAt: string;
  version: number;
};

export type RecordApproval = { latest: ApprovalRequest | null; canSubmit: boolean; locked: boolean };

export type RuleRow = {
  id: string;
  ruleName: string;
  ruleRecordType: string;
  recordTypeNameEn: string;
  recordTypeNameAr: string;
  conditionKind: "always" | "amountAtLeast" | "amountAbove";
  thresholdValue: string | null;
  thresholdCurrency: string | null;
  rulePriority: number;
  isEnabled: boolean;
  updatedAt: string;
  version: number;
  canUpdate: boolean;
};

export type Approver = { kind: "role" | "user"; id: string; nameEn: string; nameAr: string; email: string | null };
export type RuleStepDto = { position: number; stepName: string; mode: StepMode; approvers: Approver[]; roleIds: string[]; userIds: string[] };
export type Rule = {
  id: string;
  ruleName: string;
  recordType: string;
  recordTypeNameEn: string;
  recordTypeNameAr: string;
  isEnabled: boolean;
  priority: number;
  conditionKind: "always" | "amountAtLeast" | "amountAbove";
  thresholdValue: string | null;
  thresholdCurrency: string | null;
  note: string | null;
  steps: RuleStepDto[];
  createdAt: string;
  updatedAt: string;
  version: number;
  canUpdate: boolean;
};
export type RecordType = { key: string; nameEn: string; nameAr: string; hasAmount: boolean; canSubmit: boolean };
export type ApproverChoices = { people: Approver[]; roles: Approver[] };

export type DelegationRow = {
  id: string;
  fromUser: string;
  fromUserName: string;
  toUser: string;
  toUserName: string;
  toUserEmail: string | null;
  startsOn: string;
  endsOn: string;
  isEnabled: boolean;
  isActive: boolean;
  delegationNote: string | null;
  updatedAt: string;
  version: number;
  canUpdate: boolean;
};

export type DemoRow = { id: string; demoTitle: string; demoStatus: "draft" | "pending" | "approved" | "rejected"; demoTotal: string; demoCurrency: string; createdAt: string; version: number; locked: boolean };
export type Demo = {
  id: string;
  title: string;
  note: string | null;
  amount: string;
  currency: string;
  exchangeRate: string;
  baseAmount: string;
  baseCurrency: string;
  status: "draft" | "pending" | "approved" | "rejected";
  requestedBy: string;
  requestedByNameEn: string;
  requestedByNameAr: string;
  createdAt: string;
  updatedAt: string;
  version: number;
  locked: boolean;
  canUpdate: boolean;
};

/** Sent when an approval was decided, sent or called back, so lists and the home card read again. */
export const approvalsChanged = "erp:approvals-changed";
