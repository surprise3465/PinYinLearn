(() => {
  const state = {
    config: null,
    analysis: null,
    sentences: ["", "", "", ""],
    mode: "manual",
    jobId: null,
    jobStatus: null,
    draftReady: false,
    stale: false,
    analyzing: false,
    analyzeTimer: null,
    polling: null,
    aiAvailable: false
  };

  const $ = (id) => document.getElementById(id);
  const sourceText = $("sourceText");
  const charCount = $("charCount");
  const analysisBox = $("analysis");
  const newWordsBox = $("newWords");
  const sentenceFields = $("sentenceFields");
  const draftBtn = $("draftBtn");
  const draftHint = $("draftHint");
  const aiStoryBtn = $("aiStoryBtn");
  const loadSampleBtn = $("loadSample");
  const jobStatusBox = $("jobStatus");
  const jobTitle = $("jobTitle");
  const jobDetail = $("jobDetail");
  const emptyPreview = $("emptyPreview");
  const preview = $("preview");
  const draftTitle = $("draftTitle");
  const draftSubtitle = $("draftSubtitle");
  const draftSentences = $("draftSentences");
  const draftCards = $("draftCards");
  const newCount = $("newCount");
  const reuseCount = $("reuseCount");
  const publishBtn = $("publishBtn");
  const messageBox = $("message");
  const packBadge = $("packBadge");
  const aiStatus = $("aiStatus");
  const mockBadge = $("mockBadge");
  const limitText = $("limitText");

  function escapeHtml(value) {
    return String(value ?? "")
      .replaceAll("&", "&amp;")
      .replaceAll("<", "&lt;")
      .replaceAll(">", "&gt;")
      .replaceAll('"', "&quot;")
      .replaceAll("'", "&#39;");
  }

  function visibleLength(text) {
    return (text || "").replace(/\s+/g, "").length;
  }

  function showMessage(text, kind = "warn") {
    messageBox.textContent = text;
    messageBox.className = `message ${kind}`;
    messageBox.classList.remove("hidden");
  }

  function clearMessage() {
    messageBox.className = "message hidden";
    messageBox.textContent = "";
  }

  function updateCounter() {
    const limit = state.config?.maxSourceChars || 500;
    const count = visibleLength(sourceText.value);
    charCount.textContent = `${count} / ${limit}`;
    charCount.classList.toggle("over", count > limit);
    sourceText.classList.toggle("over", count > limit);
  }

  function aiIsAvailable() {
    return !!state.config && (state.config.aiConfigured || state.config.mock);
  }

  function renderSentenceFields() {
    sentenceFields.innerHTML = state.sentences.map((text, index) => `
      <div class="sentence-field">
        <label>第 ${index + 1} 句</label>
        <textarea id="sentence${index}" rows="2" placeholder="写一句完整的话">${escapeHtml(text)}</textarea>
      </div>
    `).join("");

    state.sentences.forEach((_, index) => {
      const input = $(`sentence${index}`);
      input.addEventListener("input", () => {
        state.sentences[index] = input.value;
        markDraftStale();
        updateDraftButton();
      });
    });
  }

  function setSentences(sentences) {
    state.sentences = sentences.slice(0, 4).concat(["", "", "", ""]).slice(0, 4);
    renderSentenceFields();
    markDraftStale();
    updateDraftButton();
  }

  function markDraftStale() {
    if (!state.draftReady) return;
    state.stale = true;
    publishBtn.disabled = true;
    showMessage("故事或素材已修改，当前预览会过期。请重新生成草稿后再发布。", "warn");
  }

  function updateDraftButton() {
    const sentencesReady = state.sentences.every((sentence) => sentence.trim().length > 0);
    const can = !!state.analysis?.canGenerate && sentencesReady && aiIsAvailable();
    draftBtn.disabled = !can || state.analyzing;

    if (!aiIsAvailable()) {
      draftHint.textContent = "AI 未配置，暂时不能出题。";
    } else if (!state.analysis) {
      draftHint.textContent = "先检查素材是否可用。";
    } else if (!state.analysis.canGenerate) {
      draftHint.textContent = "素材未通过检查，暂时不能生成。";
    } else if (!sentencesReady) {
      draftHint.textContent = "请填好 4 句故事。";
    } else {
      draftHint.textContent = "素材可用，可以生成关卡草稿。";
    }
  }

  function renderAnalysis(data) {
    state.analysis = data;
    const over = data.charCount > data.maxChars;
    analysisBox.className = `analysis ${data.canGenerate ? "ok" : over ? "error" : "warn"}`;
    analysisBox.innerHTML = `<span class="dot"></span>${escapeHtml(data.message)}`;

    newWordsBox.innerHTML = "";
    if (data.newWords?.length) {
      data.newWords.forEach((word) => {
        const tag = document.createElement("span");
        tag.className = "word-tag";
        tag.textContent = word;
        newWordsBox.appendChild(tag);
      });
    }
    if (data.existingWords?.length) {
      data.existingWords.slice(0, 6).forEach((word) => {
        const tag = document.createElement("span");
        tag.className = "word-tag old";
        tag.textContent = `已有：${word}`;
        newWordsBox.appendChild(tag);
      });
    }
    updateCounter();
    updateDraftButton();
  }

  async function analyzeSource() {
    const text = sourceText.value.trim();
    state.analysis = null;
    state.analyzing = true;
    updateDraftButton();
    if (!text) {
      analysisBox.className = "analysis analysis-empty";
      analysisBox.innerHTML = '<span class="dot"></span>输入素材后会自动检查新词与长度。';
      newWordsBox.innerHTML = "";
      state.analyzing = false;
      updateDraftButton();
      return;
    }

    try {
      const data = await api("/api/studio/analyze", { method: "POST", body: { sourceText: text } });
      if (!data.ok) {
        analysisBox.className = "analysis error";
        analysisBox.innerHTML = `<span class="dot"></span>${escapeHtml(data.error || "素材检查失败。")}`;
        state.analysis = null;
      } else {
        renderAnalysis(data);
      }
    } catch (error) {
      analysisBox.className = "analysis error";
      analysisBox.innerHTML = `<span class="dot"></span>${escapeHtml(error.message)}`;
      state.analysis = null;
    } finally {
      state.analyzing = false;
      updateDraftButton();
    }
  }

  function scheduleAnalyze() {
    clearTimeout(state.analyzeTimer);
    state.analyzeTimer = setTimeout(analyzeSource, 650);
  }

  async function api(path, options = {}) {
    const fetchOptions = {
      method: options.method || "GET",
      headers: { "Content-Type": "application/json" }
    };
    if (options.body !== undefined) {
      fetchOptions.body = JSON.stringify(options.body);
    }
    const response = await fetch(path, fetchOptions);
    const text = await response.text();
    let data;
    try {
      data = text ? JSON.parse(text) : {};
    } catch {
      throw new Error(`服务端返回异常（${response.status}）`);
    }
    if (!response.ok && data.error) {
      return { ok: false, ...data };
    }
    return data;
  }

  async function generateStory() {
    if (!aiIsAvailable()) {
      showMessage("还没有配置 DeepSeek API Key，无法让 AI 写故事。", "error");
      return;
    }
    if (!sourceText.value.trim()) {
      showMessage("请先输入一段故事素材。", "warn");
      sourceText.focus();
      return;
    }
    aiStoryBtn.disabled = true;
    aiStoryBtn.textContent = "AI 正在写……";
    clearMessage();
    try {
      const data = await api("/api/studio/story", {
        method: "POST",
        body: { sourceText: sourceText.value.trim(), theme: "" }
      });
      if (data.ok && Array.isArray(data.sentences) && data.sentences.length === 4) {
        setSentences(data.sentences);
        showMessage("AI 已经写好 4 句故事，可以直接修改或生成草稿。", "ok");
      } else {
        showMessage(data.error || "AI 没有返回 4 句故事，请重试。", "error");
      }
    } catch (error) {
      showMessage(error.message, "error");
    } finally {
      aiStoryBtn.disabled = false;
      aiStoryBtn.textContent = "让 AI 写 4 句";
      updateDraftButton();
    }
  }

  function renderDraft(result) {
    draftTitle.textContent = result.title || "新关卡";
    draftSubtitle.textContent = result.subtitle || "";
    newCount.textContent = `新词 ${result.stats?.selectedNewWordCount ?? 0} 个`;
    reuseCount.textContent = `复用 ${result.stats?.reusedWordCount ?? 0} 个`;

    draftSentences.innerHTML = (result.sentences || []).map((sentence, index) => `
      <div class="draft-sentence"><b>${index + 1}</b>${escapeHtml(sentence)}</div>
    `).join("");

    draftCards.innerHTML = (result.cards || []).map((card) => {
      const tag = card.wordTag || "supplement";
      const tagText = tag === "new" ? "新词" : tag === "reused" ? "复用" : "补充";
      return `
        <div class="draft-card">
          <button class="audio-button" type="button"
            data-job-id="${escapeHtml(result.jobId || state.jobId)}"
            data-asset-id="${escapeHtml(card.audioAssetId)}"
            title="播放词语">▶</button>
          <div class="card-pinyin">${escapeHtml(card.pinyin)}</div>
          <div class="card-char">${escapeHtml(card.character)}</div>
          <div class="card-word">${escapeHtml(card.word)}</div>
          <div class="card-meta">
            <span class="card-category">${escapeHtml(card.category)}</span>
            <span class="card-tag ${tag}">${tagText}</span>
          </div>
        </div>
      `;
    }).join("");

    emptyPreview.classList.add("hidden");
    preview.classList.remove("hidden");
    publishBtn.disabled = false;
    publishBtn.textContent = "审核通过并发布";
    state.draftReady = true;
    state.stale = false;
  }

  function stopPolling() {
    if (state.polling) {
      clearInterval(state.polling);
      state.polling = null;
    }
  }

  async function pollJob() {
    if (!state.jobId) return;
    try {
      const data = await api(`/api/studio/jobs/${state.jobId}`);
      state.jobStatus = data.status;
      if (data.status === "draft_ready") {
        stopPolling();
        jobStatusBox.classList.add("hidden");
        renderDraft(data.result);
        updatePackBadge();
        showMessage("草稿已生成。请检查故事、目标字和拼音，再决定是否发布。", "ok");
      } else if (data.status === "failed" || data.status === "published") {
        stopPolling();
        jobStatusBox.classList.add("hidden");
        if (data.status === "failed") {
          const details = data.result?.details;
          const detailText = Array.isArray(details)
            ? details.map((item) => item.message || item.code).join("；")
            : "";
          showMessage(`${data.error || "生成失败。"}${detailText ? ` ${detailText}` : ""}`, "error");
        }
        updatePackBadge();
      } else {
        jobTitle.textContent = data.status === "generating" ? "正在生成草稿" : "任务处理中";
        jobDetail.textContent = "正在调用 AI 出题，并准备 10 个词与 4 句故事音频……";
      }
    } catch (error) {
      stopPolling();
      jobStatusBox.classList.add("hidden");
      showMessage(error.message, "error");
    }
  }

  async function generateDraft() {
    if (!state.analysis?.canGenerate) {
      showMessage("素材还没有通过检查。", "warn");
      return;
    }
    const sentences = state.sentences.map((sentence) => sentence.trim());
    if (sentences.some((sentence) => !sentence)) {
      showMessage("请先把 4 句故事写完整。", "warn");
      return;
    }

    clearMessage();
    draftBtn.disabled = true;
    draftBtn.textContent = "正在提交……";
    preview.classList.add("hidden");
    emptyPreview.classList.add("hidden");
    jobStatusBox.classList.remove("hidden");
    jobTitle.textContent = "正在生成草稿";
    jobDetail.textContent = "AI 正在选题，随后会生成拼音与音频，请稍候……";

    try {
      const data = await api("/api/studio/drafts", {
        method: "POST",
        body: {
          sourceText: sourceText.value.trim(),
          sentences,
          theme: ""
        }
      });
      if (!data.ok) {
        throw new Error(data.error || "无法创建生成任务。");
      }
      state.jobId = data.jobId;
      state.draftReady = false;
      state.stale = false;
      stopPolling();
      state.polling = setInterval(pollJob, 1000);
      await pollJob();
    } catch (error) {
      jobStatusBox.classList.add("hidden");
      emptyPreview.classList.remove("hidden");
      showMessage(error.message, "error");
    } finally {
      draftBtn.textContent = "生成关卡草稿";
      updateDraftButton();
    }
  }

  async function publishDraft() {
    if (!state.jobId || !state.draftReady || state.stale) return;
    if (!window.confirm("发布会把当前草稿追加到默认素材包，确定继续吗？")) return;

    publishBtn.disabled = true;
    publishBtn.textContent = "正在发布……";
    clearMessage();
    try {
      const data = await api(`/api/studio/jobs/${state.jobId}/publish`, { method: "POST" });
      if (data.ok) {
        const result = data.result || {};
        showMessage(`已发布：${result.title || "新关卡"}，默认包已升级到版本 ${result.packVersion || "?"}，共 ${result.packLevelCount || "?"} 关。`, "ok");
        publishBtn.textContent = "已发布";
        publishBtn.disabled = true;
        updatePackBadge();
      } else {
        showMessage(data.error || "发布失败。", "error");
        publishBtn.disabled = false;
        publishBtn.textContent = "审核通过并发布";
      }
    } catch (error) {
      showMessage(error.message, "error");
      publishBtn.disabled = false;
      publishBtn.textContent = "审核通过并发布";
    }
  }

  async function updatePackBadge() {
    try {
      const config = await api("/api/studio/config");
      if (config.ok !== false) {
        state.config = { ...state.config, ...config };
        packBadge.textContent = `默认包 · v${config.packVersion} · ${config.packLevelCount} 关`;
      }
    } catch {
      // Keep the previous badge.
    }
  }

  function setMode(mode) {
    state.mode = mode;
    document.querySelectorAll(".mode").forEach((button) => {
      button.classList.toggle("active", button.dataset.mode === mode);
    });
    aiStoryBtn.classList.toggle("hidden", mode !== "ai");
  }

  function bindEvents() {
    sourceText.addEventListener("input", () => {
      updateCounter();
      markDraftStale();
      scheduleAnalyze();
    });

    loadSampleBtn.addEventListener("click", () => {
      sourceText.value = state.config?.sampleSource || "";
      updateCounter();
      markDraftStale();
      analyzeSource();
    });

    document.querySelectorAll(".mode").forEach((button) => {
      button.addEventListener("click", () => setMode(button.dataset.mode));
    });

    aiStoryBtn.addEventListener("click", generateStory);
    draftBtn.addEventListener("click", generateDraft);
    publishBtn.addEventListener("click", publishDraft);

    draftCards.addEventListener("click", (event) => {
      const button = event.target.closest(".audio-button");
      if (!button) return;
      const audio = new Audio(`/api/studio/jobs/${button.dataset.jobId}/audio/${button.dataset.assetId}`);
      button.classList.add("playing");
      audio.addEventListener("ended", () => button.classList.remove("playing"));
      audio.addEventListener("error", () => button.classList.remove("playing"));
      audio.play().catch(() => button.classList.remove("playing"));
    });
  }

  async function init() {
    renderSentenceFields();
    bindEvents();
    updateCounter();
    try {
      const config = await api("/api/studio/config");
      state.config = config;
      limitText.textContent = config.maxSourceChars;
      packBadge.textContent = `默认包 · v${config.packVersion} · ${config.packLevelCount} 关`;
      state.aiAvailable = !!config.aiConfigured || !!config.mock;
      if (config.mock) {
        aiStatus.textContent = "演示模式";
        aiStatus.className = "badge badge-amber";
        mockBadge.classList.remove("hidden");
      } else if (config.aiConfigured) {
        aiStatus.textContent = "DeepSeek 已连接";
        aiStatus.className = "badge badge-teal";
      } else {
        aiStatus.textContent = "AI 未配置";
        aiStatus.className = "badge badge-danger";
        showMessage("请在服务端配置 DeepSeek API Key 后再生成；也可以由管理员开启演示模式。", "warn");
      }
      updateCounter();
      updateDraftButton();
    } catch (error) {
      showMessage(`无法读取 Studio 配置：${error.message}`, "error");
    }
  }

  init();
})();
