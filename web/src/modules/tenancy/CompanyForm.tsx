import { useEffect, useId, useRef, useState, type FormEvent, type KeyboardEvent } from "react";
import { api } from "../../kernel/api";
import { BooleanField, CountryField, PhoneField, SelectField, TextAreaField, TextField } from "../../kernel/forms/fields";
import { SearchSelect } from "../../kernel/forms/SearchSelect";
import { FormSection, RecordForm, type RecordNavigation } from "../../kernel/forms/RecordForm";
import { useRecordForm, type RecordFormState } from "../../kernel/forms/useRecordForm";
import { useI18n } from "../../kernel/i18n";
import { useSession } from "../../kernel/session";
import { loadAll } from "./records";
import { tinOf, trnDigits } from "./trn";
import { companiesChanged, type BranchRow, type Company } from "./types";
import { emirates, problemOf, useMonths, useLocalName, type Emirate, type FieldErrors } from "./ui";

type Draft = {
  code: string;
  legalNameEn: string;
  legalNameAr: string;
  arabicLegalNameRequired: boolean;
  tradeLicenceNumber: string;
  tradeLicenceAuthority: string;
  taxRegistrationNumber: string;
  baseCurrency: string;
  fiscalYearStartMonth: string;
  fiscalYearStartDay: string;
  addressLine1: string;
  addressLine2: string;
  city: string;
  emirate: Emirate | "";
  poBox: string;
  country: string;
  addressAr: string;
  phone: string;
  email: string;
  website: string;
  isActive: boolean;
};

const blank: Draft = Object.freeze({
  code: "",
  legalNameEn: "",
  legalNameAr: "",
  arabicLegalNameRequired: false,
  tradeLicenceNumber: "",
  tradeLicenceAuthority: "",
  taxRegistrationNumber: "",
  baseCurrency: "AED",
  fiscalYearStartMonth: "1",
  fiscalYearStartDay: "1",
  addressLine1: "",
  addressLine2: "",
  city: "",
  emirate: "",
  poBox: "",
  country: "AE",
  addressAr: "",
  phone: "",
  email: "",
  website: "",
  isActive: true,
});

function draftOf(c: Company | null): Draft {
  if (!c) return { ...blank };
  return {
    code: c.code,
    legalNameEn: c.legalNameEn,
    legalNameAr: c.legalNameAr,
    arabicLegalNameRequired: c.arabicLegalNameRequired === true,
    tradeLicenceNumber: c.tradeLicenceNumber ?? "",
    tradeLicenceAuthority: c.tradeLicenceAuthority ?? "",
    taxRegistrationNumber: c.taxRegistrationNumber ?? "",
    baseCurrency: c.baseCurrency,
    fiscalYearStartMonth: String(c.fiscalYearStartMonth),
    fiscalYearStartDay: String(c.fiscalYearStartDay),
    addressLine1: c.addressLine1 ?? "",
    addressLine2: c.addressLine2 ?? "",
    city: c.city ?? "",
    emirate: c.emirate ?? "",
    poBox: c.poBox ?? "",
    country: c.country,
    addressAr: c.addressAr ?? "",
    phone: c.phone ?? "",
    email: c.email ?? "",
    website: c.website ?? "",
    isActive: c.isActive,
  };
}

const optional = (value: string) => (value.trim() === "" ? null : value.trim());

/** Currencies offered first; any ISO 4217 code is accepted. */
const currencies = Object.freeze(["AED", "SAR", "OMR", "QAR", "BHD", "KWD", "USD", "EUR", "GBP", "INR", "PKR", "CNY"]);

/** Create or edit one company (the shared record form: keys, unsaved changes, server errors,
 * previous and next, print in English or Arabic); once saved, its branches can be added below. */
export function CompanyForm({ id, onSaved, onClose, nav }: { id: string | null; onSaved: (id: string) => void; onClose: () => void; nav?: RecordNavigation }) {
  const { t, language } = useI18n();
  const { can } = useSession();
  const months = useMonths();
  const name = useLocalName();
  const [justCreated, setJustCreated] = useState(false);
  // The company record is shared by every branch: changing it needs every branch of it (the
  // server answers 403 companyNeedsEveryBranch otherwise), so the form is read-only with the reason.
  const [everyBranch, setEveryBranch] = useState(true);
  // Company codes are unique across the workspace: changing one needs every company of it (the
  // server answers 403 companyNeedsEveryCompany otherwise; critic p02 round 7), so the code is
  // read-only with the reason for anyone else. A new company is offered only to them (CompaniesPage).
  const [everyCompany, setEveryCompany] = useState(true);
  // A role given in one company counts only there (critic p02 round 11): the server says whether
  // the user's roles let them change this company (canUpdate) and add a branch to it (canAddBranch).
  const [canUpdate, setCanUpdate] = useState(true);
  const [canAddBranch, setCanAddBranch] = useState(true);
  const form = useRecordForm<Company, Draft>({
    load: id === null ? undefined : (signal) => api<Company>("GET", `/api/tenancy/companies/${id}`, undefined, { signal }).then((c) => {
      setEveryBranch(c.everyBranch !== false);
      setEveryCompany(c.everyCompany !== false);
      setCanUpdate(c.canUpdate !== false);
      setCanAddBranch(c.canAddBranch !== false);
      return c;
    }),
    initial: draftOf,
    canEdit: id === null ? can("tenancy.companies.create") : can("tenancy.companies.update") && everyBranch && canUpdate,
    save: (draft, company) => {
      const body = {
        code: draft.code.trim(),
        legalNameEn: draft.legalNameEn,
        legalNameAr: draft.legalNameAr,
        arabicLegalNameRequired: draft.arabicLegalNameRequired,
        tradeLicenceNumber: optional(draft.tradeLicenceNumber),
        tradeLicenceAuthority: optional(draft.tradeLicenceAuthority),
        taxRegistrationNumber: optional(draft.taxRegistrationNumber),
        baseCurrency: draft.baseCurrency.trim().toUpperCase(),
        fiscalYearStartMonth: Number.parseInt(draft.fiscalYearStartMonth, 10) || null,
        fiscalYearStartDay: Number.parseInt(draft.fiscalYearStartDay, 10) || null,
        addressLine1: optional(draft.addressLine1),
        addressLine2: optional(draft.addressLine2),
        city: optional(draft.city),
        emirate: draft.emirate === "" ? null : draft.emirate,
        poBox: optional(draft.poBox),
        country: draft.country.trim().toUpperCase(),
        addressAr: optional(draft.addressAr),
        phone: optional(draft.phone),
        email: optional(draft.email),
        website: optional(draft.website),
        isActive: draft.isActive,
        version: company?.version ?? null,
      };
      return company === null
        ? api<Company>("POST", "/api/tenancy/companies", body)
        : api<Company>("PUT", `/api/tenancy/companies/${company.id}`, body);
    },
    onSaved: (saved, created) => {
      // A new company's next step is its first branch: the branch line takes the focus.
      setJustCreated(created);
      onSaved(saved.id);
      window.dispatchEvent(new Event(companiesChanged));
    },
  }, id);
  const company = form.record;
  const bind = form.bind;
  const trn = bind("taxRegistrationNumber");
  const arabicEmpty = form.draft.legalNameAr.trim() === "";
  const legalNameArField = bind("legalNameAr");
  // The hint is left out while the server's refusal says the same under the field (critic p02
  // round 10: both at once made the row tall and left a gap beside the English name).
  const legalNameAr = (
    <TextField field={legalNameArField} label={t("tenancy.company.legalNameAr")} dir="rtl" maxLength={200}
      required={form.draft.arabicLegalNameRequired} autoFocus={id === null && language === "ar"}
      hint={arabicEmpty && legalNameArField.errors.length === 0 ? t(form.draft.arabicLegalNameRequired ? "tenancy.company.legalNameArRequiredHint" : "tenancy.company.legalNameArMissing") : undefined} />
  );

  return (
    <RecordForm
      form={form}
      record={{ type: "tenancy.companies", id }}
      label={t("tenancy.company.form")}
      title={company ? `${company.code} · ${name(company.legalNameEn, company.legalNameAr)}` : t("tenancy.company.new")}
      onClose={onClose}
      nav={nav}
      readOnlyReason={company && can("tenancy.companies.update") ? (!canUpdate ? t("tenancy.company.roleElsewhere") : !everyBranch ? t("tenancy.company.someBranchesOnly") : undefined) : undefined}
      document={company ? { report: "tenancy.companyProfile", parameter: "company", id: company.id } : undefined}
      after={
        company && (
          <>
            <CompanyLogo company={company} editable={can("tenancy.companies.update") && everyBranch && canUpdate} onChange={form.adopt} />
            {can("tenancy.branches.read") && <CompanyBranches companyId={company.id} companyName={company.legalNameEn} companyNameAr={company.legalNameAr} defaultEmirate={company.emirate ?? ""} autoFocus={justCreated} everyBranch={everyBranch} canAdd={canAddBranch} />}
          </>
        )
      }
    >
      <FormSection title={t("tenancy.company.general")}>
        {/* On an Arabic screen the Arabic legal name comes first and a new company starts there
            (critic p02 round 9), as the branch line does; the English one is still required. */}
        {language === "ar" && legalNameAr}
        <TextField field={bind("legalNameEn")} label={t("tenancy.company.legalNameEn")} dir="ltr" maxLength={200} required autoFocus={id === null && language !== "ar"} />
        {language !== "ar" && legalNameAr}
        <TextField field={bind("code")} label={t("tenancy.company.code")} dir="ltr" maxLength={20} upper
          disabled={id !== null && !everyCompany}
          hint={id !== null && !everyCompany ? t("tenancy.company.codeNeedsEveryCompany") : t("tenancy.company.codeHint")} />
        <BooleanField field={bind("isActive")} label={t("tenancy.common.active")} />
        {/* After the code, so the names-then-code keyboard path is unchanged. */}
        <BooleanField field={bind("arabicLegalNameRequired")} label={t("tenancy.company.arabicLegalNameRequired")} />
      </FormSection>
      <FormSection title={t("tenancy.company.registration")}>
        <TextField field={bind("tradeLicenceNumber")} label={t("tenancy.company.tradeLicenceNumber")} dir="ltr" maxLength={50} />
        <TextField field={bind("tradeLicenceAuthority")} label={t("tenancy.company.tradeLicenceAuthority")} maxLength={100} />
        {/* Arabic-Indic digits typed on an Arabic keyboard show as 0 to 9 at once (owner 2026-10-17). */}
        <TextField field={{ ...trn, onChange: (value: string) => trn.onChange(trnDigits(value)) }} label={t("tenancy.company.taxRegistrationNumber")} dir="ltr" inputMode="numeric" maxLength={40}
          hint={company?.legacyTaxRegistrationNumber && form.draft.taxRegistrationNumber.trim() === ""
            ? t("tenancy.company.legacyTaxRegistrationNumber", { number: company.legacyTaxRegistrationNumber })
            : tinOf(form.draft.taxRegistrationNumber) !== null
              ? `${t("tenancy.company.taxRegistrationNumberHint")} ${t("tenancy.company.tinHint", { tin: tinOf(form.draft.taxRegistrationNumber)! })}`
              : t("tenancy.company.taxRegistrationNumberHint")} />
      </FormSection>
      <FormSection title={t("tenancy.company.accounting")}>
        <TextField field={bind("baseCurrency")} label={t("tenancy.company.baseCurrency")} dir="ltr" maxLength={3} upper list="tenancy-currencies" hint={t("tenancy.company.baseCurrencyHint")} />
        <datalist id="tenancy-currencies">
          {currencies.map((c) => (
            <option key={c} value={c} />
          ))}
        </datalist>
        <SelectField field={bind("fiscalYearStartMonth")} label={t("tenancy.company.fiscalYearStartMonth")} options={months} />
        <TextField field={bind("fiscalYearStartDay")} label={t("tenancy.company.fiscalYearStartDay")} dir="ltr" inputMode="numeric" maxLength={2} />
      </FormSection>
      <AddressFields form={form} />
      <FormSection title={t("tenancy.company.contact")}>
        <PhoneField field={bind("phone")} label={t("tenancy.address.phone")} />
        <TextField field={bind("email")} label={t("tenancy.address.email")} dir="ltr" type="email" maxLength={254} />
        <TextField field={bind("website")} label={t("tenancy.company.website")} dir="ltr" type="url" maxLength={200} />
      </FormSection>
    </RecordForm>
  );
}

type AddressDraft = { addressLine1: string; addressLine2: string; city: string; emirate: Emirate | ""; poBox: string; country: string; addressAr: string };

/** Address fields shared by companies and branches. */
export function AddressFields<R, D extends AddressDraft>({ form }: { form: RecordFormState<R, D> }) {
  const { t } = useI18n();
  const bind = form.bind as unknown as RecordFormState<R, AddressDraft>["bind"];
  return (
    <FormSection title={t("tenancy.address.title")}>
      <TextField field={bind("addressLine1")} label={t("tenancy.address.line1")} maxLength={200} />
      <TextField field={bind("addressLine2")} label={t("tenancy.address.line2")} maxLength={200} />
      <TextField field={bind("city")} label={t("tenancy.address.city")} maxLength={100} />
      <SelectField
        field={bind("emirate")}
        label={t("tenancy.address.emirate")}
        empty={t("tenancy.address.noEmirate")}
        options={emirates.map((e) => ({ value: e, label: t(`tenancy.emirate.${e}`) }))}
      />
      <TextField field={bind("poBox")} label={t("tenancy.address.poBox")} dir="ltr" maxLength={20} />
      <CountryField field={bind("country")} label={t("tenancy.address.country")} />
      <TextAreaField field={bind("addressAr")} label={t("tenancy.address.arabic")} dir="rtl" maxLength={400} />
    </FormSection>
  );
}

function CompanyLogo({ company, editable, onChange }: { company: Company; editable: boolean; onChange: (c: Company) => void }) {
  const { t } = useI18n();
  const [message, setMessage] = useState<string | null>(null);
  const upload = async (file: File) => {
    setMessage(null);
    const data = await new Promise<string>((resolve, reject) => {
      const reader = new FileReader();
      reader.onload = () => resolve(String(reader.result));
      reader.onerror = () => reject(reader.error);
      reader.readAsDataURL(file);
    });
    try {
      onChange(await api<Company>("PUT", `/api/tenancy/companies/${company.id}/logo`, { contentType: file.type, data }));
    } catch (error) {
      const problem = problemOf(error);
      setMessage(Object.values(problem.fields).flat().map((f) => f.message).join(" ") || problem.message);
    }
  };
  const remove = async () => {
    setMessage(null);
    try {
      await api<void>("DELETE", `/api/tenancy/companies/${company.id}/logo`);
      onChange({ ...company, hasLogo: false, logoHash: null });
    } catch (error) {
      // A refusal (no longer allowed, the company changed elsewhere) is said, not lost.
      setMessage(problemOf(error).message);
    }
  };
  return (
    <section className="record-section" aria-label={t("tenancy.company.logo")}>
      <h3>{t("tenancy.company.logo")}</h3>
      <div className="logo-row">
        {company.hasLogo ? (
          <img className="logo" src={`/api/tenancy/companies/${company.id}/logo?v=${company.logoHash}`} alt={t("tenancy.company.logoAlt", { code: company.code })} />
        ) : (
          <span className="muted">{t("tenancy.company.noLogo")}</span>
        )}
        {editable && (
          <>
            <label className="button">
              {t("tenancy.company.uploadLogo")}
              <input
                type="file"
                accept="image/png,image/jpeg,image/webp"
                className="visually-hidden"
                onChange={(e) => {
                  const file = e.target.files?.[0];
                  if (file) void upload(file);
                  e.target.value = "";
                }}
              />
            </label>
            {company.hasLogo && (
              <button type="button" className="button" onClick={() => void remove()}>
                {t("tenancy.company.removeLogo")}
              </button>
            )}
          </>
        )}
      </div>
      <p className="muted">{t("tenancy.company.logoHint")}</p>
      {message && (
        <div className="alert" role="alert">
          {message}
        </div>
      )}
    </section>
  );
}

type QuickBranch = { code: string; nameEn: string; nameAr: string; city: string; emirate: Emirate | "" };
const emptyBranch: QuickBranch = Object.freeze({ code: "", nameEn: "", nameAr: "", city: "", emirate: "" });

/** The start of a new branch's English name: a UAE branch trades under its company's name
 * followed by its own ("Falcon Logistics LLC - Jebel Ali Branch"), so the line starts with the
 * company's name and the user types only the branch's part. */
export const branchNamePrefix = (companyName: string) => (companyName.trim() === "" ? "" : `${companyName.trim()} - `);

/** A branch name the user left at the prefix alone is the company's name itself. */
export const branchNameOf = (typed: string) => typed.replace(/\s+-\s*$/, "");

/** The English name a new branch is saved with. Left at the company's name alone it is the
 * company's name (its head office), except where the branch's own Arabic name was typed: then the
 * branch is not the head office and its English name is not known, so none is saved (critic p02
 * round 9: an Arabic user's branch "فرع المصفح" was saved as the company's English name, code HQ). */
export function englishNameOf(draft: { nameEn: string; nameAr: string }, companyName: string, companyNameAr: string): string {
  const english = branchNameOf(draft.nameEn);
  const arabic = branchNameOf(draft.nameAr).trim();
  const ownArabic = arabic !== "" && arabic !== companyNameAr.trim();
  return ownArabic && english.trim() === companyName.trim() ? "" : english;
}

/** The company's branches, with a one-line form to add another (Enter saves). A new branch
 * starts in the company's emirate, its English name with the company's; right after the company
 * is created the line has the focus, the caret after the company's name. On an Arabic screen the
 * Arabic name comes first, starts with the company's Arabic name and has the focus (critic p02
 * round 6: an Arabic user's branch name went into the English name, with the Arabic name empty). */
function CompanyBranches({ companyId, companyName, companyNameAr, defaultEmirate, autoFocus, everyBranch, canAdd }: {
  companyId: string;
  companyName: string;
  companyNameAr: string;
  defaultEmirate: Emirate | "";
  autoFocus: boolean;
  /** False when the user works in only some of the company's branches: a branch is added only by
   * someone who works in every branch (the server answers 403 tenancy.branchNeedsEveryBranch). */
  everyBranch: boolean;
  /** False when the user's roles do not let them add a branch in this company (a role given in
   * another company counts only there; the server answers 403 permissionNotHeldInCompany). */
  canAdd: boolean;
}) {
  const { t, language } = useI18n();
  const arabic = language === "ar";
  const { can } = useSession();
  const [branches, setBranches] = useState<BranchRow[]>([]);
  const fresh = (): QuickBranch => ({
    ...emptyBranch,
    nameEn: branchNamePrefix(companyName),
    nameAr: arabic ? branchNamePrefix(companyNameAr) : "",
    emirate: defaultEmirate,
  });
  const [draft, setDraft] = useState<QuickBranch>(fresh);
  const [errors, setErrors] = useState<FieldErrors>({});
  const [message, setMessage] = useState<string | null>(null);
  // Said after a branch is added with its Arabic name only (critic p02 round 10: nothing asked
  // for the English name, and English lists and documents showed it blank or in Arabic).
  const [notice, setNotice] = useState<string | null>(null);
  const nameRef = useRef<HTMLInputElement>(null);

  // Only the latest read fills the table: a read started earlier (when the form opened) that
  // answers after the read following a new branch would otherwise put the stale table back.
  const latestRead = useRef(0);
  const load = () => {
    const read = ++latestRead.current;
    return loadAll<BranchRow>("/api/tenancy/branches", `companyId eq '${companyId}'`)
      .then((rows) => {
        if (read === latestRead.current) setBranches(rows);
      })
      .catch((e) => {
        if (read === latestRead.current) setMessage(problemOf(e).message);
      });
  };

  useEffect(() => {
    void load();
    return () => {
      // A read still running when the form closes or moves to another company is ignored.
      latestRead.current++;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [companyId]);

  /** Focus the name with the caret at its end (after the company's name). */
  const focusName = () => {
    const input = nameRef.current;
    if (!input) return;
    input.focus();
    input.setSelectionRange(input.value.length, input.value.length);
  };

  useEffect(() => {
    if (autoFocus) focusName();
  }, [autoFocus]);

  const add = async (event: FormEvent | KeyboardEvent<HTMLFormElement>) => {
    event.preventDefault();
    setMessage(null);
    setNotice(null);
    const nameEn = englishNameOf(draft, companyName, companyNameAr);
    try {
      const created = await api<{ code?: string } | undefined>("POST", "/api/tenancy/branches", {
        companyId,
        code: draft.code.trim(),
        nameEn,
        nameAr: branchNameOf(draft.nameAr),
        city: optional(draft.city),
        emirate: draft.emirate === "" ? null : draft.emirate,
        country: "AE",
        isActive: true,
      });
      setDraft(fresh());
      setErrors({});
      if (nameEn.trim() === "") setNotice(t("tenancy.branch.addedWithoutEnglish", { code: created?.code ?? "" }));
      window.dispatchEvent(new Event(companiesChanged));
      await load();
      focusName();
    } catch (error) {
      const problem = problemOf(error);
      setErrors(problem.fields);
      setMessage(problem.message);
    }
  };

  /** Ctrl+S or Ctrl+Enter on a branch line that holds something typed adds the branch, as Enter does
   * (critic p02 round 8: Ctrl+S, the save key of every form, left the typed line pending). An
   * untouched line leaves the key to the company form. */
  const lineKeys = (event: KeyboardEvent<HTMLFormElement>) => {
    const saveKey = (event.ctrlKey || event.metaKey) && !event.altKey && (event.key === "Enter" || event.code === "KeyS" || event.key.toLowerCase() === "s");
    if (!saveKey || event.defaultPrevented || event.nativeEvent.isComposing) return;
    const untouched = fresh();
    const typed = (Object.keys(untouched) as (keyof QuickBranch)[]).some((key) => draft[key].trim() !== untouched[key].trim());
    if (typed) void add(event);
  };

  const lineId = useId();
  const set = (key: keyof QuickBranch) => (e: { target: { value: string } }) =>
    setDraft((d) => ({ ...d, [key]: key === "code" ? e.target.value.toUpperCase() : e.target.value }));
  const invalid = (field: string) => (errors[field]?.length ? true : undefined);
  const nameArInput = (
    <input ref={arabic ? nameRef : undefined} name="branchNameAr" value={draft.nameAr} onChange={set("nameAr")} placeholder={t("tenancy.branch.nameAr")} aria-label={t("tenancy.branch.nameAr")} aria-invalid={invalid("nameAr")} dir="rtl" maxLength={200} />
  );

  return (
    <section className="record-section" aria-label={t("tenancy.branches.title")}>
      <h3>{t("tenancy.company.branches", { count: branches.length })}</h3>
      <table className="grid compact">
        <thead>
          <tr>
            <th scope="col">{t("tenancy.branch.code")}</th>
            <th scope="col">{t("tenancy.branch.nameEn")}</th>
            <th scope="col">{t("tenancy.branch.nameAr")}</th>
            <th scope="col">{t("tenancy.address.city")}</th>
            <th scope="col">{t("tenancy.address.emirate")}</th>
          </tr>
        </thead>
        <tbody>
          {branches.map((b) => (
            <tr key={b.id} className={b.isActive ? undefined : "inactive"}>
              <td dir="ltr">{b.code}</td>
              <td dir="ltr">{(b.nameEn ?? "").trim() === "" ? <span className="muted">{t("tenancy.branch.noEnglishName")}</span> : b.nameEn}</td>
              <td dir="rtl">{b.nameAr}</td>
              <td>{b.city}</td>
              <td>{b.emirate ? t(`tenancy.emirate.${b.emirate}`) : ""}</td>
            </tr>
          ))}
        </tbody>
      </table>
      {branches.length === 0 && <p className="muted">{t("tenancy.company.noBranches")}</p>}
      {can("tenancy.branches.create") && everyBranch && canAdd && (
        <form className="quick-add" onSubmit={add} onKeyDown={lineKeys} aria-label={t("tenancy.branch.add")} aria-keyshortcuts="Enter Control+S Control+Enter">
          {arabic && nameArInput}
          <input ref={arabic ? undefined : nameRef} name="branchNameEn" value={draft.nameEn} onChange={set("nameEn")} placeholder={t("tenancy.branch.nameEn")} aria-label={t("tenancy.branch.nameEn")} aria-invalid={invalid("nameEn")} dir="ltr" maxLength={200} />
          {!arabic && nameArInput}
          <input name="branchCode" value={draft.code} onChange={set("code")} placeholder={t("tenancy.branch.codeOptional")} aria-label={t("tenancy.branch.codeOptional")} aria-invalid={invalid("code")} dir="ltr" maxLength={20} />
          <input name="branchCity" value={draft.city} onChange={set("city")} placeholder={t("tenancy.address.city")} aria-label={t("tenancy.address.city")} maxLength={100} />
          <SearchSelect
            id={`${lineId}-emirate`}
            name="branchEmirate"
            inputName="branchEmirateSearch"
            value={draft.emirate}
            empty={t("tenancy.address.emirateUnset")}
            options={emirates.map((e) => ({ value: e, label: t(`tenancy.emirate.${e}`) }))}
            label={t("tenancy.address.emirate")}
            placeholder={t("tenancy.address.emirate")}
            onChange={(value) => set("emirate")({ target: { value } })}
          />
          <button type="submit" className="button">
            {t("tenancy.branch.add")}
          </button>
        </form>
      )}
      {notice && (
        <p className="notice" role="status" data-notice="no-english-name">
          {notice}
        </p>
      )}
      {message && (
        <div className="alert" role="alert">
          {message}
          {Object.entries(errors).map(([field, list]) => (
            <div key={field}>{list.map((e) => e.message).join(" ")}</div>
          ))}
        </div>
      )}
    </section>
  );
}
