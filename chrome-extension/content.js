(function () {
  if (window.top !== window.self) return;
  if (window.__videograbButtonInjected) return;
  window.__videograbButtonInjected = true;

  const SUPPORTED_HOSTS = [
    /(^|\.)bilibili\.com$/i, /(^|\.)b23\.tv$/i,
    /(^|\.)xiaohongshu\.com$/i, /(^|\.)xhslink\.com$/i,
    /(^|\.)douyin\.com$/i, /(^|\.)iesdouyin\.com$/i,
    /(^|\.)weibo\.com$/i, /(^|\.)weibo\.cn$/i,
    /(^|\.)cctv\.com$/i,
    /(^|\.)news\.cn$/i, /(^|\.)xinhuanet\.com$/i,
    /(^|\.)huya\.com$/i,
    /(^|\.)toutiao\.com$/i,
    /(^|\.)twitter\.com$/i, /(^|\.)x\.com$/i,
    /(^|\.)pornhub\.com$/i
  ];

  function isSupportedSite() {
    const host = location.hostname || "";
    return SUPPORTED_HOSTS.some((re) => re.test(host));
  }

  function hasGenericVideo() {
    const meta = document.querySelector('meta[property="og:video"], meta[property="og:video:url"], meta[name="twitter:player"]');
    if (meta && meta.content && /^https?:\/\//i.test(meta.content)) return true;
    const videos = document.querySelectorAll("video");
    for (const v of videos) {
      if (v.videoWidth >= 200 || v.offsetWidth >= 240 || v.offsetHeight >= 160) return true;
    }
    return false;
  }

  function shouldShow() {
    if (!/^https?:\/\//i.test(location.href)) return false;
    return isSupportedSite() || hasGenericVideo();
  }

  const host = document.createElement("div");
  host.id = "videograb-extension-root";
  host.style.position = "fixed";
  host.style.right = "22px";
  host.style.bottom = "88px";
  host.style.zIndex = "2147483647";
  host.style.display = "none";
  document.documentElement.appendChild(host);
  const shadow = host.attachShadow({ mode: "open" });

  shadow.innerHTML = `
    <style>
      .vg-btn {
        width: 48px; height: 48px; border-radius: 50%; border: none; cursor: pointer;
        background: linear-gradient(135deg, #3B82F6, #2E6BF6); color: #fff;
        box-shadow: 0 6px 18px rgba(46, 107, 246, .40); display: flex;
        align-items: center; justify-content: center; transition: transform .15s, box-shadow .15s;
        padding: 0; outline: none;
      }
      .vg-btn:hover { transform: scale(1.08); box-shadow: 0 8px 22px rgba(46, 107, 246, .55); }
      .vg-btn:disabled { opacity: .7; cursor: default; }
      .vg-btn svg { width: 24px; height: 24px; display: block; }
      .vg-toast {
        position: fixed; right: 22px; bottom: 146px; max-width: 300px;
        background: #1F2937; color: #fff; font: 13px/1.4 "Microsoft YaHei UI", "Segoe UI", sans-serif;
        padding: 10px 14px; border-radius: 8px; box-shadow: 0 6px 18px rgba(0,0,0,.2);
        opacity: 0; transform: translateY(6px); transition: opacity .2s, transform .2s;
        pointer-events: none; white-space: normal;
      }
      .vg-toast.show { opacity: 1; transform: translateY(0); }
      .vg-toast.error { background: #DC2626; }
    </style>
    <button class="vg-btn" id="vgDownload" title="用 VideoGrab 下载当前页面" aria-label="用 VideoGrab 下载当前页面">
      <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round">
        <path d="M12 3v12"></path>
        <path d="M7 10l5 5 5-5"></path>
        <path d="M4 19h16"></path>
      </svg>
    </button>
    <div class="vg-toast" id="vgToast"></div>
  `;

  const btn = shadow.getElementById("vgDownload");
  const toast = shadow.getElementById("vgToast");
  let toastTimer = null;

  function showToast(text, isError) {
    toast.textContent = text;
    toast.className = "vg-toast show" + (isError ? " error" : "");
    if (toastTimer) clearTimeout(toastTimer);
    toastTimer = setTimeout(() => { toast.className = "vg-toast"; }, 3200);
  }

  btn.addEventListener("click", () => {
    btn.disabled = true;
    try {
      chrome.runtime.sendMessage({
        type: "videograb-download",
        url: location.href,
        title: document.title || ""
      }, (resp) => {
        btn.disabled = false;
        if (chrome.runtime.lastError) {
          showToast("调用失败：请先在 VideoGrab「浏览器插件」页安装本地通信组件", true);
          return;
        }
        if (resp && resp.ok) {
          showToast("已发送到 VideoGrab，正在提取并下载…", false);
        } else {
          showToast("调用失败：" + ((resp && resp.error) || "请先在 VideoGrab 中安装本地通信组件"), true);
        }
      });
    } catch (e) {
      btn.disabled = false;
      showToast("插件通信失败，请刷新页面后重试", true);
    }
  });

  function refreshVisibility() {
    host.style.display = shouldShow() ? "block" : "none";
  }

  refreshVisibility();
  setInterval(refreshVisibility, 2000);
  window.addEventListener("popstate", refreshVisibility);
  window.addEventListener("hashchange", refreshVisibility);
})();