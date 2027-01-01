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
  const byCode = new Map(countries.map(x => [x[0], x]));

  async function getResolution() {
    try {
      const response = await fetch("/api/pricing/country", { credentials: "same-origin", cache: "no-store" });
      if (response.ok) return await response.json();
    } catch (_) {}
    return null;
  }

  async function detectCountry(resolution) {
    if (resolution && resolution.countryCode && resolution.countryCode !== "ZZ" && byCode.has(resolution.countryCode))
      return { code: resolution.countryCode, source: resolution.source || "server" };

    try {
      const controller = new AbortController();
      const timer = setTimeout(() => controller.abort(), 2500);
      const response = await fetch("https://ipapi.co/country/", { cache: "no-store", signal: controller.signal });
      clearTimeout(timer);
      if (response.ok) {
        const code = (await response.text()).trim().toUpperCase();
        if (byCode.has(code)) return { code, source: "geoip" };
      }
    } catch (_) {}

    try {
      const locale = new Intl.Locale(navigator.language || "en").maximize();
      if (locale.region && byCode.has(locale.region.toUpperCase()))
        return { code: locale.region.toUpperCase(), source: "browser-locale" };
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
    title.textContent = "País e moeda / Country and currency";
    const note = document.createElement("p");
    note.className = "mt-1 text-xs text-slate-500";
    note.textContent = "Os preços são apresentados de acordo com o país selecionado.";
    copy.append(title, note);

    const select = document.createElement("select");
    select.id = "serviceapp-country-select";
    select.className = "min-w-56 rounded-xl border border-slate-300 bg-white px-3 py-2 text-sm font-medium text-slate-900 outline-none focus:border-blue-600 focus:ring-2 focus:ring-blue-100";
    const placeholder = document.createElement("option");
    placeholder.value = "";
    placeholder.textContent = "Selecione o país / Select country";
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
      try {
        await saveCountry(select.value);
        window.location.reload();
      } catch (_) {
        select.disabled = false;
        note.textContent = "Não foi possível guardar a seleção. Tente novamente.";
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

  function hideLegacyPriceFallbacks(catalog) {
    if (!catalog.subscriptionPricingAvailable) {
      document.querySelectorAll("#planos p").forEach(node => {
        if (/R\$|BRL|€|MX\$/i.test(node.textContent || "")) node.hidden = true;
      });
      const calculator = document.querySelector("#calculadora");
      if (calculator) calculator.hidden = true;
    }

    const rates = catalog.channelRates || {};
    if (!rates.sms || !rates.whatsapp) {
      document.querySelectorAll("#comunicacao p").forEach(node => {
        if (/R\$|BRL|a partir de|from /i.test(node.textContent || "")) node.hidden = true;
      });
    }
  }

  function showUnavailableMessage(catalog) {
    if (document.querySelector("#serviceapp-pricing-unavailable")) return;
    const selector = document.querySelector("#serviceapp-country-pricing");
    if (!selector) return;
    const message = document.createElement("p");
    message.id = "serviceapp-pricing-unavailable";
    message.className = "mx-auto mt-3 max-w-6xl rounded-xl border border-blue-100 bg-blue-50 px-4 py-3 text-sm text-blue-900";
    message.textContent = "Ainda não existe uma tabela de preços publicada para " +
      (catalog.countryName || catalog.countryCode) +
      ". Selecione outro país ou contacte a ServiceApp.";
    selector.insertAdjacentElement("afterend", message);
  }

  function renderChannelBundles(catalog) {
    if (!Array.isArray(catalog.channelBundles) || catalog.channelBundles.length === 0 ||
        document.querySelector("#serviceapp-channel-bundles")) return;
    const communication = document.querySelector("#comunicacao");
    if (!communication) return;
    const panel = document.createElement("div");
    panel.id = "serviceapp-channel-bundles";
    panel.className = "mx-auto mt-6 grid max-w-6xl gap-3 md:grid-cols-2";
    const title = document.createElement("h3");
    title.className = "md:col-span-2 text-lg font-semibold text-slate-900";
    title.textContent = "Pacotes pré-pagos / Prepaid message bundles";
    panel.appendChild(title);
    for (const bundle of catalog.channelBundles) {
      const card = document.createElement("div");
      card.className = "rounded-2xl border border-slate-200 bg-white p-4 shadow-sm";
      const name = document.createElement("p");
      name.className = "text-sm font-semibold capitalize text-slate-900";
      name.textContent = bundle.channel + " · " + bundle.packageSize + " mensagens / mês";
      const amount = document.createElement("p");
      amount.className = "mt-2 text-xl font-bold tabular-nums text-blue-800";
      amount.textContent = new Intl.NumberFormat(undefined, {
        style: "currency", currency: bundle.currencyCode
      }).format(bundle.priceAmount);
      card.append(name, amount);
      panel.appendChild(card);
    }
    communication.appendChild(panel);
  }

  async function loadCatalog() {
    const response = await fetch("/api/billing/catalog", { credentials: "same-origin", cache: "no-store" });
    if (!response.ok) return;
    const catalog = await response.json();
    if (!catalog || !catalog.countryCode) return;
    hideLegacyPriceFallbacks(catalog);
    if (!catalog.pricingAvailable) showUnavailableMessage(catalog);
    renderChannelBundles(catalog);
  }

  async function waitForPricingRoot() {
    const existing = document.querySelector("#planos");
    if (existing) return existing;
    return new Promise(resolve => {
      const observer = new MutationObserver(() => {
        const root = document.querySelector("#planos");
        if (root) { observer.disconnect(); resolve(root); }
      });
      observer.observe(document.documentElement, { childList: true, subtree: true });
      setTimeout(() => { observer.disconnect(); resolve(null); }, 10000);
    });
  }

  async function start() {
    const root = await waitForPricingRoot();
    if (!root) return;
    const resolution = await getResolution();
    let code = resolution && resolution.countryCode && byCode.has(resolution.countryCode)
      ? resolution.countryCode
      : null;

    if (!code) {
      const detected = await detectCountry(resolution);
      code = detected?.code || null;
      if (code && sessionStorage.getItem("serviceapp_country_bootstrap") !== code) {
        try {
          await saveCountry(code);
          sessionStorage.setItem("serviceapp_country_bootstrap", code);
          window.location.reload();
          return;
        } catch (_) {}
      }
    }

    insertSelector(code);
    await loadCatalog();
  }

  if (document.readyState === "loading")
    document.addEventListener("DOMContentLoaded", () => { void start(); }, { once: true });
  else
    void start();
})();
