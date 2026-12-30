(function () {
  "use strict";

  function getInputs(container) {
    return Array.prototype.slice.call(
      container.querySelectorAll("input.ryzcore-otp-input"));
  }

  function collect(inputs) {
    return inputs.map(function (input) { return input.value || ""; }).join("");
  }

  function isComplete(inputs, code) {
    return code.length === inputs.length && /^[0-9]+$/.test(code);
  }

  function focusInput(input) {
    if (!input) return;
    try {
      input.focus();
      input.select();
    } catch (_) {
      // Focus can be rejected by the WebView when it is not ready yet.
    }
  }

  function emit(container, state) {
    var inputs = getInputs(container);
    var code = collect(inputs);
    var complete = isComplete(inputs, code);
    if (complete) {
      if (state.lastCompleteCode === code) return;
      state.lastCompleteCode = code;
      state.dotNetRef.invokeMethodAsync("NotifyOtpChanged", code, true).catch(function () { });
      return;
    }

    state.lastCompleteCode = "";
    state.dotNetRef.invokeMethodAsync("NotifyOtpChanged", code, false).catch(function () { });
  }

  function setCode(container, digits, startIndex, state) {
    var inputs = getInputs(container);
    if (!inputs.length) return;

    var chars = digits.split("");
    if (chars.length > inputs.length) {
      chars = chars.slice(0, inputs.length);
    }

    var start = Math.max(0, Math.min(startIndex || 0, inputs.length - 1));
    if (start + chars.length > inputs.length) {
      start = Math.max(0, inputs.length - chars.length);
    }

    if (start === 0) {
      inputs.forEach(function (input) { input.value = ""; });
    }

    chars.forEach(function (char, offset) {
      var target = inputs[start + offset];
      if (target) target.value = char;
    });

    var nextIndex = Math.min(start + chars.length, inputs.length - 1);
    focusInput(inputs[nextIndex]);
    emit(container, state);
  }

  function handleInput(container, state, event) {
    var input = event.target;
    var inputs = getInputs(container);
    var index = inputs.indexOf(input);
    if (index < 0) return;

    var raw = input.value || "";
    var digits = raw.replace(/[^0-9]/g, "");

    if (digits.length === 0) {
      input.value = "";
      emit(container, state);
      return;
    }

    if (digits.length > 1) {
      var allEmpty = inputs.every(function (item) { return !item.value; });
      setCode(container, digits, allEmpty || index === 0 ? 0 : index, state);
      return;
    }

    input.value = digits;
    if (index < inputs.length - 1) {
      focusInput(inputs[index + 1]);
    }
    emit(container, state);
  }

  function handleKeyDown(container, state, event) {
    var input = event.target;
    var inputs = getInputs(container);
    var index = inputs.indexOf(input);
    if (index < 0) return;

    if (event.key === "Backspace" && !input.value && index > 0) {
      event.preventDefault();
      inputs[index - 1].value = "";
      focusInput(inputs[index - 1]);
      emit(container, state);
      return;
    }

    if (event.key === "ArrowLeft" && index > 0) {
      event.preventDefault();
      focusInput(inputs[index - 1]);
      return;
    }

    if (event.key === "ArrowRight" && index < inputs.length - 1) {
      event.preventDefault();
      focusInput(inputs[index + 1]);
      return;
    }

    if (event.key === "Enter") {
      event.preventDefault();
      var inputsNow = getInputs(container);
      var code = collect(inputsNow);
      if (isComplete(inputsNow, code)) {
        if (state.lastCompleteCode !== code) {
          state.lastCompleteCode = code;
          state.dotNetRef.invokeMethodAsync("NotifyOtpChanged", code, true).catch(function () { });
        }
      }
    }
  }

  function handlePaste(container, state, event) {
    var clipboard = event.clipboardData || window.clipboardData;
    if (!clipboard) return;

    var text = clipboard.getData("text") || "";
    var digits = text.replace(/[^0-9]/g, "");
    if (!digits) return;

    event.preventDefault();
    var inputs = getInputs(container);
    var index = inputs.indexOf(event.target);
    if (index < 0) index = 0;

    if (digits.length === 1) {
      inputs[index].value = digits;
      focusInput(inputs[Math.min(index + 1, inputs.length - 1)]);
      emit(container, state);
      return;
    }

    var allEmpty = inputs.every(function (item) { return !item.value; });
    setCode(container, digits, allEmpty ? 0 : index, state);
  }

  function handleFocus(event) {
    try {
      event.target.select();
    } catch (_) {
      // Selection is best-effort.
    }
  }

  window.ryzcoreOtp = {
    init(container, dotNetRef, autoFocus) {
      if (!container || !dotNetRef) return;
      if (container.__ryzcoreOtp) {
        window.ryzcoreOtp.dispose(container);
      }

      var state = {
        dotNetRef: dotNetRef,
        lastCompleteCode: "",
        onInput: null,
        onKeyDown: null,
        onPaste: null,
        onFocus: null,
      };

      state.onInput = function (event) { handleInput(container, state, event); };
      state.onKeyDown = function (event) { handleKeyDown(container, state, event); };
      state.onPaste = function (event) { handlePaste(container, state, event); };
      state.onFocus = handleFocus;

      var inputs = getInputs(container);
      inputs.forEach(function (input) {
        input.addEventListener("input", state.onInput);
        input.addEventListener("keydown", state.onKeyDown);
        input.addEventListener("paste", state.onPaste);
        input.addEventListener("focus", state.onFocus);
      });

      container.__ryzcoreOtp = state;

      if (autoFocus) {
        window.setTimeout(function () {
          var current = getInputs(container);
          focusInput(current[0]);
        }, 60);
      }
    },

    clear(container, focusFirst) {
      if (!container) return;
      var state = container.__ryzcoreOtp;
      var inputs = getInputs(container);
      inputs.forEach(function (input) { input.value = ""; });
      if (state) state.lastCompleteCode = "";
      if (focusFirst) {
        window.setTimeout(function () {
          var current = getInputs(container);
          focusInput(current[0]);
        }, 60);
      }
    },

    focus(container) {
      if (!container) return;
      var inputs = getInputs(container);
      var firstEmpty = inputs.filter(function (input) { return !input.value; })[0];
      focusInput(firstEmpty || inputs[0]);
    },

    dispose(container) {
      if (!container) return;
      var state = container.__ryzcoreOtp;
      if (!state) return;

      var inputs = getInputs(container);
      inputs.forEach(function (input) {
        input.removeEventListener("input", state.onInput);
        input.removeEventListener("keydown", state.onKeyDown);
        input.removeEventListener("paste", state.onPaste);
        input.removeEventListener("focus", state.onFocus);
      });

      delete container.__ryzcoreOtp;
    },
  };
})();
