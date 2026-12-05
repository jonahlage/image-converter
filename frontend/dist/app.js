"use strict";
// API_BASE: reads from a global set by the hosting page, or falls back to localhost for development
const API_BASE = window.__API_BASE__ || "http://localhost:5000/image-converter";
const state = {
    originalFile: null,
    originalPreviewUrl: null,
    convertedBlobUrl: null,
    convertedFileName: null,
    isConverting: false,
    conversionTimeMs: null,
};
function $(id) {
    return document.getElementById(id);
}
function init() {
    const dropzone = $("dropzone");
    const fileInput = $("fileInput");
    const convertBtn = $("convertBtn");
    const downloadBtn = $("downloadBtn");
    const clearBtn = $("clearBtn");
    const formatSelect = $("formatSelect");
    const qualityInput = $("qualityInput");
    const losslessInput = $("losslessInput");
    dropzone.addEventListener("dragover", (e) => {
        e.preventDefault();
        dropzone.classList.add("dragover");
    });
    dropzone.addEventListener("dragleave", () => {
        dropzone.classList.remove("dragover");
    });
    dropzone.addEventListener("drop", (e) => {
        e.preventDefault();
        dropzone.classList.remove("dragover");
        const dt = e.dataTransfer;
        if (dt?.files.length) {
            handleFile(dt.files[0]);
        }
    });
    dropzone.addEventListener("click", () => fileInput.click());
    fileInput.addEventListener("change", () => {
        if (fileInput.files?.length) {
            handleFile(fileInput.files[0]);
        }
    });
    formatSelect.addEventListener("change", syncQualityControls);
    qualityInput.addEventListener("input", () => {
        $("qualityValue").textContent = qualityInput.value;
    });
    losslessInput.addEventListener("change", syncQualityControls);
    syncQualityControls();
    convertBtn.addEventListener("click", convert);
    downloadBtn.addEventListener("click", download);
    clearBtn.addEventListener("click", clear);
}
function usesQuality(format) {
    return format === "1" || format === "2";
}
function syncQualityControls() {
    const format = $("formatSelect").value;
    const lossless = $("losslessInput").checked && format === "2";
    $("qualityGroup").hidden = !usesQuality(format) || lossless;
    $("losslessGroup").hidden = format !== "2";
    $("qualityInput").disabled = lossless;
    $("qualityValue").textContent = $("qualityInput").value;
}
function handleFile(file) {
    if (state.originalPreviewUrl)
        URL.revokeObjectURL(state.originalPreviewUrl);
    if (state.convertedBlobUrl)
        URL.revokeObjectURL(state.convertedBlobUrl);
    state.originalFile = file;
    state.originalPreviewUrl = URL.createObjectURL(file);
    state.convertedBlobUrl = null;
    state.convertedFileName = null;
    state.conversionTimeMs = null;
    const origImg = $("originalImage");
    origImg.src = state.originalPreviewUrl;
    origImg.style.display = "block";
    $("originalPlaceholder").style.display = "none";
    const ext = file.name.split(".").pop()?.toUpperCase() || "?";
    const sizeKb = (file.size / 1024).toFixed(1);
    $("originalInfo").textContent = `${file.name} — ${ext} — ${sizeKb} KB`;
    $("convertedImage").style.display = "none";
    $("convertedPlaceholder").style.display = "flex";
    $("convertedInfo").textContent = "Waiting for conversion...";
    hideSizeCompare();
    $("downloadBtn").disabled = true;
    $("convertBtn").disabled = false;
    $("status").textContent = `Loaded "${file.name}" — choose a format and click Convert`;
    $("status").className = "status info";
}
async function convert() {
    if (!state.originalFile)
        return;
    const formatSelect = $("formatSelect");
    const qualityInput = $("qualityInput");
    const losslessInput = $("losslessInput");
    const widthInput = $("widthInput");
    const heightInput = $("heightInput");
    const convertBtn = $("convertBtn");
    const outputFormat = formatSelect.value;
    const resizeWidth = widthInput.value;
    const resizeHeight = heightInput.value;
    let url = `${API_BASE}/local/convert?outputFormat=${outputFormat}`;
    if (usesQuality(outputFormat)) {
        if (outputFormat === "2" && losslessInput.checked) {
            url += "&lossless=true";
        }
        else {
            url += `&quality=${qualityInput.value || "85"}`;
        }
    }
    if (resizeWidth)
        url += `&resizeWidth=${resizeWidth}`;
    if (resizeHeight)
        url += `&resizeHeight=${resizeHeight}`;
    const formData = new FormData();
    formData.append("file", state.originalFile);
    state.isConverting = true;
    convertBtn.disabled = true;
    convertBtn.textContent = "Converting...";
    $("status").textContent = "Converting...";
    $("status").className = "status info";
    const startTime = performance.now();
    try {
        const response = await fetch(url, {
            method: "POST",
            body: formData,
        });
        const elapsed = performance.now() - startTime;
        state.conversionTimeMs = Math.round(elapsed);
        if (!response.ok) {
            const err = await response.json();
            throw new Error(err.error || `HTTP ${response.status}`);
        }
        const blob = await response.blob();
        const contentDisposition = response.headers.get("content-disposition");
        let fileName = "converted";
        if (contentDisposition) {
            const match = contentDisposition.match(/filename=([^;]+)/);
            if (match)
                fileName = match[1].replace(/['"]/g, "");
        }
        if (state.convertedBlobUrl)
            URL.revokeObjectURL(state.convertedBlobUrl);
        state.convertedBlobUrl = URL.createObjectURL(blob);
        state.convertedFileName = fileName;
        const convImg = $("convertedImage");
        const nonPreviewFormats = ["3", "4"]; // Bmp=3, Tiff=4
        if (nonPreviewFormats.includes(outputFormat)) {
            convImg.style.display = "none";
            $("convertedPlaceholder").style.display = "flex";
            $("convertedPlaceholder").innerHTML =
                `<span class="placeholder-icon">✅</span><span>Converted to ${fileName}</span><span style="font-size:0.85rem;opacity:0.6;">Browser can't preview this format — use Download</span>`;
        }
        else {
            convImg.src = state.convertedBlobUrl;
            convImg.style.display = "block";
            $("convertedPlaceholder").style.display = "none";
        }
        const sizeKb = (blob.size / 1024).toFixed(1);
        $("convertedInfo").textContent = `${fileName} — ${sizeKb} KB — ${state.conversionTimeMs}ms`;
        showSizeCompare(state.originalFile.size, blob.size);
        $("downloadBtn").disabled = false;
        $("status").textContent = `Conversion complete in ${state.conversionTimeMs}ms`;
        $("status").className = "status success";
    }
    catch (err) {
        $("status").textContent = `Error: ${err.message}`;
        $("status").className = "status error";
    }
    finally {
        state.isConverting = false;
        convertBtn.disabled = false;
        convertBtn.textContent = "Convert";
    }
}
function showSizeCompare(originalBytes, outputBytes) {
    const compare = $("sizeCompare");
    const percent = originalBytes > 0 ? ((outputBytes - originalBytes) / originalBytes) * 100 : 0;
    const rounded = (Math.round(percent * 10) / 10).toFixed(1);
    const sign = percent > 0 ? "+" : "";
    compare.textContent = `${formatBytes(originalBytes)} → ${formatBytes(outputBytes)} (${sign}${rounded}%)`;
    compare.classList.toggle("smaller", percent < 0);
    compare.classList.toggle("larger", percent > 0);
    compare.hidden = false;
}
function hideSizeCompare() {
    const compare = $("sizeCompare");
    compare.hidden = true;
    compare.textContent = "";
    compare.classList.remove("smaller", "larger");
}
function formatBytes(bytes) {
    if (bytes < 1024)
        return `${bytes} B`;
    if (bytes < 1024 * 1024)
        return `${(bytes / 1024).toFixed(1)} KB`;
    return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
}
function download() {
    if (!state.convertedBlobUrl || !state.convertedFileName)
        return;
    const a = document.createElement("a");
    a.href = state.convertedBlobUrl;
    a.download = state.convertedFileName;
    a.click();
}
function clear() {
    if (state.originalPreviewUrl)
        URL.revokeObjectURL(state.originalPreviewUrl);
    if (state.convertedBlobUrl)
        URL.revokeObjectURL(state.convertedBlobUrl);
    state.originalFile = null;
    state.originalPreviewUrl = null;
    state.convertedBlobUrl = null;
    state.convertedFileName = null;
    state.conversionTimeMs = null;
    $("originalImage").style.display = "none";
    $("originalPlaceholder").style.display = "flex";
    $("originalInfo").textContent = "No file selected";
    $("convertedImage").style.display = "none";
    $("convertedPlaceholder").style.display = "flex";
    $("convertedPlaceholder").innerHTML =
        `<span class="placeholder-icon">🖼️</span><span>Converted image will appear here</span>`;
    $("convertedInfo").textContent = "Waiting for conversion...";
    hideSizeCompare();
    $("convertBtn").disabled = true;
    $("downloadBtn").disabled = true;
    $("fileInput").value = "";
    $("status").textContent = "Upload an image to get started";
    $("status").className = "status info";
}
document.addEventListener("DOMContentLoaded", init);
//# sourceMappingURL=app.js.map