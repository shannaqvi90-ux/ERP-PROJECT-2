import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { I18nProvider } from "./kernel/i18n";
import { applyLook, followSystem } from "./kernel/theme";
import { OperatorApp } from "./modules/platform/operator/OperatorApp";
import "./design/tokens.css";
import "./styles.css";
import "./modules/platform/operator/operator.css";

// The platform operator console's page (p17): served only by the operator console's own process (operator.html), never by the
// workspaces' application.
applyLook();
followSystem();

createRoot(document.getElementById("root")!).render(
  <StrictMode>
    <I18nProvider>
      <OperatorApp />
    </I18nProvider>
  </StrictMode>,
);
