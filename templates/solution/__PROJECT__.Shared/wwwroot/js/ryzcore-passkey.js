window.ryzcorePasskey = {
  isSupported() {
    return !!(window.PublicKeyCredential && navigator.credentials);
  },
  async create(optionsJson) {
    const options = JSON.parse(optionsJson);
    options.challenge = this._fromB64Url(options.challenge);
    options.user.id = this._fromB64Url(options.user.id);
    if (options.excludeCredentials) {
      options.excludeCredentials = options.excludeCredentials.map(c => ({ ...c, id: this._fromB64Url(c.id) }));
    }
    const cred = await navigator.credentials.create({ publicKey: options });
    return JSON.stringify({
      id: cred.id,
      rawId: this._toB64Url(new Uint8Array(cred.rawId)),
      type: cred.type,
      response: {
        attestationObject: this._toB64Url(new Uint8Array(cred.response.attestationObject)),
        clientDataJSON: this._toB64Url(new Uint8Array(cred.response.clientDataJSON)),
        transports: cred.response.getTransports ? cred.response.getTransports() : []
      },
      clientExtensionResults: cred.getClientExtensionResults ? cred.getClientExtensionResults() : {}
    });
  },
  async get(optionsJson) {
    const options = JSON.parse(optionsJson);
    options.challenge = this._fromB64Url(options.challenge);
    if (options.allowCredentials) {
      options.allowCredentials = options.allowCredentials.map(c => ({ ...c, id: this._fromB64Url(c.id) }));
    }
    const cred = await navigator.credentials.get({ publicKey: options });
    return JSON.stringify({
      id: cred.id,
      rawId: this._toB64Url(new Uint8Array(cred.rawId)),
      type: cred.type,
      response: {
        authenticatorData: this._toB64Url(new Uint8Array(cred.response.authenticatorData)),
        clientDataJSON: this._toB64Url(new Uint8Array(cred.response.clientDataJSON)),
        signature: this._toB64Url(new Uint8Array(cred.response.signature)),
        userHandle: cred.response.userHandle ? this._toB64Url(new Uint8Array(cred.response.userHandle)) : null
      },
      clientExtensionResults: cred.getClientExtensionResults ? cred.getClientExtensionResults() : {}
    });
  },
  _fromB64Url(value) {
    const base64 = value.replace(/-/g, '+').replace(/_/g, '/');
    const pad = '='.repeat((4 - base64.length % 4) % 4);
    const bin = atob(base64 + pad);
    const bytes = new Uint8Array(bin.length);
    for (let i = 0; i < bin.length; i++) bytes[i] = bin.charCodeAt(i);
    return bytes;
  },
  _toB64Url(bytes) {
    let bin = '';
    bytes.forEach(b => bin += String.fromCharCode(b));
    return btoa(bin).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/g, '');
  }
};
