/** Records the approvals screens' tests serve (API shapes as the server answers them). */
export const requestRow = () => ({
  id: "r1", recordTitleEn: "Office chairs", recordTitleAr: "كراسي مكتب", requestType: "approvals.demo_requests", typeNameEn: "Purchase request (demo)", typeNameAr: "طلب شراء (تجريبي)",
  requestAmount: "7500", requestCurrency: "AED", requestStatus: "pending", submittedByEn: "Fatima Al Zaabi", submittedByAr: "فاطمة الزعابي", submittedAt: "2026-11-20T08:00:00Z", decidedAt: null,
  recordId: "m1", version: 3, canRecall: false,
});

export const request = () => ({
  id: "r1", recordType: "approvals.demo_requests", typeNameEn: "Purchase request (demo)", typeNameAr: "طلب شراء (تجريبي)", recordId: "m1", recordTitleEn: "Office chairs", recordTitleAr: "كراسي مكتب",
  recordRoute: "/approvals/demo/m1", amount: "7500", currency: "AED", exchangeRate: "1", baseAmount: "7500", baseCurrency: "AED", status: "pending", ruleId: "l1", ruleName: "Purchase requests of AED 5,000 or more",
  submittedBy: "u2", submittedByNameEn: "Fatima Al Zaabi", submittedByNameAr: "فاطمة الزعابي", submittedAt: "2026-11-20T08:00:00Z", decidedAt: null, submitComment: "Needed this month", decisionComment: null, currentPosition: 1,
  steps: [{ position: 1, stepName: "Administrator approval", mode: "any", status: "active", tasks: [{ id: "k1", userId: "u1", nameEn: "Mariam Al Mansoori", nameAr: "مريم المنصوري", status: "open", decidedAt: null, decidedByNameEn: null, decidedByNameAr: null, comment: null }] }],
  events: [{ kind: "submitted", actorNameEn: "Fatima Al Zaabi", actorNameAr: "فاطمة الزعابي", onBehalfNameEn: null, onBehalfNameAr: null, stepPosition: null, comment: "Needed this month", at: "2026-11-20T08:00:00Z" }, { kind: "stepStarted", actorNameEn: null, actorNameAr: null, onBehalfNameEn: null, onBehalfNameAr: null, stepPosition: 1, comment: null, at: "2026-11-20T08:00:00Z" }],
  canDecide: true, canRecall: false, updatedAt: "2026-11-20T08:00:00Z", version: 3,
});

export const approvedRequest = () => ({
  ...request(), status: "approved", currentPosition: null, decidedAt: "2026-11-20T09:00:00Z", canDecide: false,
  steps: [{ position: 1, stepName: "Administrator approval", mode: "any", status: "approved", tasks: [{ id: "k1", userId: "u1", nameEn: "Mariam Al Mansoori", nameAr: "مريم المنصوري", status: "approved", decidedAt: "2026-11-20T09:00:00Z", decidedByNameEn: "Mariam Al Mansoori", decidedByNameAr: "مريم المنصوري", comment: null }] }],
});

export const ruleRow = () => ({
  id: "l1", ruleName: "Purchase requests of AED 5,000 or more", ruleRecordType: "approvals.demo_requests", recordTypeNameEn: "Purchase request (demo)", recordTypeNameAr: "طلب شراء (تجريبي)", conditionKind: "amountAtLeast",
  thresholdValue: "5000", thresholdCurrency: "AED", rulePriority: 10, isEnabled: true, updatedAt: "2026-11-01T00:00:00Z", version: 2, canUpdate: true,
});

export const rule = () => ({
  id: "l1", ruleName: "Purchase requests of AED 5,000 or more", recordType: "approvals.demo_requests", recordTypeNameEn: "Purchase request (demo)", recordTypeNameAr: "طلب شراء (تجريبي)", isEnabled: true, priority: 10,
  conditionKind: "amountAtLeast", thresholdValue: "5000", thresholdCurrency: "AED", note: null,
  steps: [{ position: 1, stepName: "Administrator approval", mode: "any", approvers: [{ kind: "role", id: "ro1", nameEn: "Administrator", nameAr: "مدير النظام", email: null }], roleIds: ["ro1"], userIds: [] }],
  createdAt: "2026-11-01T00:00:00Z", updatedAt: "2026-11-01T00:00:00Z", version: 2, canUpdate: true,
});

export const recordTypes = () => [{ key: "approvals.demo_requests", nameEn: "Purchase request (demo)", nameAr: "طلب شراء (تجريبي)", hasAmount: true, canSubmit: true }];

export const delegationRow = () => ({
  id: "d1", fromUser: "u1", fromUserName: "Mariam Al Mansoori", toUser: "u2", toUserName: "Fatima Al Zaabi", toUserEmail: "admin.ar@alnoor.example", startsOn: "2026-12-01", endsOn: "2026-12-08", isEnabled: true, isActive: false,
  delegationNote: "Annual leave", updatedAt: "2026-11-01T00:00:00Z", version: 1, canUpdate: true,
});

export const demoRow = () => ({ id: "m1", demoTitle: "Office chairs", demoStatus: "draft", demoTotal: "7500", demoCurrency: "AED", createdAt: "2026-11-20T07:00:00Z", version: 1, locked: false });
export const demo = () => ({
  id: "m1", title: "Office chairs", note: null, amount: "7500", currency: "AED", exchangeRate: "1", baseAmount: "7500", baseCurrency: "AED", status: "draft", requestedBy: "u2",
  requestedByNameEn: "Fatima Al Zaabi", requestedByNameAr: "فاطمة الزعابي", createdAt: "2026-11-20T07:00:00Z", updatedAt: "2026-11-20T07:00:00Z", version: 1, locked: false, canUpdate: true,
});
