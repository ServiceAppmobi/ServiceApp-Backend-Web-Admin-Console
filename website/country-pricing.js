(() => {
  "use strict";

  const countries = [
    ["AG","Antigua and Barbuda","XCD"],["AR","Argentina","ARS"],["BB","Barbados","BBD"],
    ["BO","Bolivia","BOB"],["BR","Brazil","BRL"],["BS","Bahamas","BSD"],["BZ","Belize","BZD"],
    ["CA","Canada","CAD"],["CL","Chile","CLP"],["CO","Colombia","COP"],["CR","Costa Rica","CRC"],
    ["DM","Dominica","XCD"],["DO","Dominican Republic","DOP"],["EC","Ecuador","USD"],
    ["GD","Grenada","XCD"],["GT","Guatemala","GTQ"],["GY","Guyana","GYD"],["HK","Hong Kong","HKD"],
    ["HN","Honduras","HNL"],["HT","Haiti","HTG"],["ID","Indonesia","IDR"],["IE","Ireland","EUR"],
    ["JM","Jamaica","JMD"],["KN","Saint Kitts and Nevis","XCD"],["LC","Saint Lucia","XCD"],
    ["MX","Mexico","MXN"],["NI","Nicaragua","NIO"],["PA","Panama","USD"],["PE","Peru","PEN"],
    ["PH","Philippines","PHP"],["PL","Poland","PLN"],["PT","Portugal","EUR"],["PY","Paraguay","PYG"],
    ["SG","Singapore","SGD"],["SR","Suriname","SRD"],["TT","Trinidad and Tobago","TTD"],
    ["US","United States","USD"],["UY","Uruguay","UYU"],["VC","Saint Vincent and the Grenadines","XCD"],
    ["VE","Venezuela","VES"],["VN","Vietnam","VND"],["ES","Spain","EUR"],["GB","United Kingdom","GBP"]
  ];
  const byCode = new Map(countries.map(country => [country[0], country]));

  async function getResolution() {
    try {
      const response = await fetch("/api/pricing/country", {
        credentials: "same-origin",
        cache: "no-store"
      });
      if (response.ok) return await response.json();
    } catch (_) {}
    return null;
  }

  async function saveCountry(code) {
    const response = await fetch("/api/pricing/country", {
      method: "POST",
      credentials: "same-origin",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ countryCode: code })
    });
    if (!response.ok) throw new Error("Could not save country selection.");
    return response.json();
  }

  function makeCountrySelector(selectedCode) {
    const wrapper = document.createElement("div");
    wrapper.id = "serviceapp-country-pricing";
    wrapper.className = "mx-auto mt-5 flex max-w-6xl flex-wrap items-center justify-between gap-3 rounded-2xl border border-slate-200 bg-white px-4 py-3 shadow-sm";

    const copy = document.createElement("div");
    copy.className = "min-w-0";
    const title = document.createElement("p");
    title.className = "text-sm font-semibold text-slate-900";
    title.textContent = "Country and currency";
    const note = document.createElement("p");
    note.className = "mt-1 text-xs text-slate-500";
    note.textContent = "Prices are shown for the selected billing country.";
    copy.append(title, note);

    const select = document.createElement("select");
    select.id = "serviceapp-country-select";
    select.className = "min-w-56 rounded-xl border border-slate-300 bg-white px-3 py-2 text-sm font-medium text-slate-900 outline-none focus:border-blue-600 focus:ring-2 focus:ring-blue-100";
    const placeholder = document.createElement("option");
    placeholder.value = "";
    placeholder.textContent = "Select country";
    select.appendChild(placeholder);

    for (const [code, name, currency] of countries) {
      const option = document.createElement("option");
      option.value = code;
      option.textContent = name + " (" + currency + ")";
      select.appendChild(option);
    }

    select.value = selectedCode || "";
    select.addEventListener("change", async () => {
      if (!select.value) return;
      select.disabled = true;
      note.textContent = "Saving country selection…";
      try {
        await saveCountry(select.value);
        window.location.reload();
      } catch (_) {
        select.disabled = false;
        note.textContent = "Could not save selection. Please try again.";
      }
    });

    wrapper.append(copy, select);
    return wrapper;
  }

  function insertSelector(code) {
    const section = document.querySelector("#planos");
    if (!section || document.querySelector("#serviceapp-country-pricing")) return;
    const heading = section.querySelector("h2") || section.firstElementChild;
    const wrapper = makeCountrySelector(code);
    if (heading && heading.parentElement) heading.parentElement.insertAdjacentElement("afterend", wrapper);
    else section.insertAdjacentElement("afterbegin", wrapper);
  }

  function hideLegacyPriceFallbacks() {
    const pricePattern = /R\\$|BRL|MX\\$|USD|EUR|GBP|CAD|ARS|CLP|COP|\\€/i;
    document.querySelectorAll("#planos p, #comunicacao p, #calculadora p").forEach(node => {
      if (pricePattern.test(node.textContent || "")) node.hidden = true;
    });
    const calculator = document.querySelector("#calculadora");
    if (calculator) calculator.hidden = true;
  }

  function showMessage(messageText) {
    const selector = document.querySelector("#serviceapp-country-pricing");
    if (!selector || document.querySelector("#serviceapp-pricing-message")) return;
    const message = document.createElement("p");
    message.id = "serviceapp-pricing-message";
    message.className = "mx-auto mt-3 max-w-6xl rounded-xl border border-blue-100 bg-blue-50 px-4 py-3 text-sm text-blue-900";
    message.textContent = messageText;
    selector.insertAdjacentElement("afterend", message);
  }

  function renderPublishedPrices(catalog) {
    const section = document.querySelector("#planos");
    if (!section || document.querySelector("#serviceapp-published-prices")) return;

    const prices = Array.isArray(catalog.prices) ? catalog.prices : [];
    if (prices.length === 0) {
      showMessage("There are currently no approved prices for " +
        (catalog.countryCode || "the selected country") +
        ". Please select another country or contact ServiceApp.");
      return;
    }

    const grid = document.createElement("div");
    grid.id = "serviceapp-published-prices";
    grid.className = "mx-auto mt-6 grid max-w-6xl gap-4 sm:grid-cols-2 lg:grid-cols-3";

    for (const item of prices) {
      if (!item || !item.currencyCode || !Number.isFinite(Number(item.unitPrice))) continue;
      const card = document.createElement("article");
      card.className = "rounded-2xl border border-slate-200 bg-white p-5 shadow-sm";

      const name = document.createElement("h3");
      name.className = "text-base font-semibold text-slate-900";
      name.textContent = item.displayName || item.serviceCode || "ServiceApp service";

      const amount = document.createElement("p");
      amount.className = "mt-3 text-2xl font-bold tabular-nums text-blue-800";
      amount.textContent = new Intl.NumberFormat(undefined, {
        style: "currency",
        currency: item.currencyCode
      }).format(Number(item.unitPrice));

      const unit = document.createElement("p");
      unit.className = "mt-1 text-sm text-slate-500";
      unit.textContent = item.billingUnit ? "per " + item.billingUnit : "local tariff";

      const category = document.createElement("p");
      category.className = "mt-2 text-xs text-slate-500";
      category.textContent = item.rateCategory || item.serviceCode || "";

      card.append(name, amount, unit);
      if (category.textContent) card.appendChild(category);
      grid.appendChild(card);
    }

    if (grid.childElementCount > 0) section.appendChild(grid);
    else showMessage("No approved prices are available for this country yet.");
  }

  async function loadCatalog() {
    hideLegacyPriceFallbacks();
    const response = await fetch("/api/pricing/catalog", {
      credentials: "same-origin",
      cache: "no-store"
    });
    if (!response.ok) {
      showMessage("Localized pricing is temporarily unavailable. Please try again later.");
      return;
    }
    const catalog = await response.json();
    if (!catalog || !catalog.countryCode) {
      showMessage("Select a country to view local prices.");
      return;
    }
    renderPublishedPrices(catalog);
  }

  async function waitForPricingRoot() {
    const existing = document.querySelector("#planos");
    if (existing) return existing;
    return new Promise(resolve => {
      const observer = new MutationObserver(() => {
        const root = document.querySelector("#planos");
        if (root) {
          observer.disconnect();
          resolve(root);
        }
      });
      observer.observe(document.documentElement, { childList: true, subtree: true });
      setTimeout(() => {
        observer.disconnect();
        resolve(null);
      }, 10000);
    });
  }

  async function start() {
    const root = await waitForPricingRoot();
    if (!root) return;

    const resolution = await getResolution();
    const code = resolution && resolution.countryCode && byCode.has(resolution.countryCode)
      ? resolution.countryCode
      : null;

    insertSelector(code);
    await loadCatalog();
  }

  if (document.readyState === "loading") {
    document.addEventListener("DOMContentLoaded", () => { void start(); }, { once: true });
  } else {
    void start();
  }
})();
