(function () {
  "use strict";

  function saveBase64(fileName, contentType, base64) {
    const binary = atob(base64 || "");
    const chunkSize = 0x8000;
    const chunks = [];

    for (let offset = 0; offset < binary.length; offset += chunkSize) {
      const slice = binary.slice(offset, offset + chunkSize);
      const bytes = new Uint8Array(slice.length);
      for (let i = 0; i < slice.length; i++) {
        bytes[i] = slice.charCodeAt(i);
      }
      chunks.push(bytes);
    }

    const blob = new Blob(chunks, { type: contentType || "application/octet-stream" });
    const url = URL.createObjectURL(blob);
    const link = document.createElement("a");
    link.href = url;
    link.download = fileName || "download.bin";
    link.style.display = "none";
    document.body.appendChild(link);
    link.click();
    link.remove();
    window.setTimeout(function () {
      URL.revokeObjectURL(url);
    }, 1000);
  }

  window.ryzcoreDownload = { saveBase64 };
})();
