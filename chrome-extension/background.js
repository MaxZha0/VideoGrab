const HOST_NAME = "com.videograb.native";

function sendToHost(payload) {
  return new Promise((resolve) => {
    try {
      chrome.runtime.sendNativeMessage(HOST_NAME, payload, (response) => {
        if (chrome.runtime.lastError) {
          resolve({ ok: false, error: chrome.runtime.lastError.message || "本地通信组件未安装" });
          return;
        }
        resolve(response || { ok: false, error: "本地通信组件未返回结果" });
      });
    } catch (e) {
      resolve({ ok: false, error: String(e) });
    }
  });
}

chrome.runtime.onMessage.addListener((msg, sender, sendResponse) => {
  if (!msg || msg.type !== "videograb-download") return;
  const url = (msg.url || "").trim();
  if (!/^https?:\/\//i.test(url)) {
    sendResponse({ ok: false, error: "只支持 http/https 页面" });
    return true;
  }
  sendToHost({ action: "download", url, title: msg.title || "" }).then(sendResponse);
  return true;
});

chrome.action.onClicked.addListener(async (tab) => {
  const url = (tab && tab.url) || "";
  if (!/^https?:\/\//i.test(url)) return;
  const res = await sendToHost({ action: "download", url, title: (tab && tab.title) || "" });
  if (tab && tab.id != null && chrome.action) {
    try {
      chrome.action.setBadgeBackgroundColor({ color: res && res.ok ? "#2E6BF6" : "#DC2626", tabId: tab.id });
      chrome.action.setBadgeText({ text: res && res.ok ? "OK" : "!", tabId: tab.id });
      setTimeout(() => {
        try { chrome.action.setBadgeText({ text: "", tabId: tab.id }); } catch (e) { }
      }, 3000);
    } catch (e) { }
  }
});