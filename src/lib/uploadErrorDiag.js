// Sanitize upload/network errors for Metro logs. Never include tokens, URLs
// with secrets, headers, or absolute file paths.

function sanitizeText(value) {
  if (value == null) return null;
  let text = String(value);
  text = text.replace(/Bearer\s+[A-Za-z0-9\-._~+/=]+/gi, 'Bearer [redacted]');
  text = text.replace(/token=[^&\s]+/gi, 'token=[redacted]');
  // Collapse absolute file URIs to scheme + extension only.
  text = text.replace(
    /file:\/\/[^\s"']+/gi,
    (match) => {
      const ext = (match.split('?')[0].match(/\.([A-Za-z0-9]+)$/) || [])[1];
      return ext ? `file://[path].${ext}` : 'file://[path]';
    },
  );
  if (text.length > 400) text = text.slice(0, 400) + '…';
  return text;
}

function describeUri(uri) {
  if (!uri || typeof uri !== 'string') {
    return { present: false, scheme: null, hasExtension: false };
  }
  const withoutQuery = uri.split('?')[0];
  const scheme = withoutQuery.includes(':') ? withoutQuery.split(':')[0] : null;
  const hasExtension = /\.[A-Za-z0-9]+$/.test(withoutQuery);
  return { present: true, scheme, hasExtension };
}

function describeRequestUrl(baseUrl, assessmentId) {
  let host = null;
  try {
    host = baseUrl ? new URL(baseUrl).host : null;
  } catch {
    host = null;
  }
  return {
    host,
    method: 'POST',
    pathTemplate: '/api/account/body-assessments/{id}/photos',
    assessmentIdFormat: assessmentId
      ? /^[0-9a-f-]{36}$/i.test(String(assessmentId))
        ? 'uuid'
        : 'non-uuid'
      : 'missing',
  };
}

function describeFormDataFile(file) {
  return {
    fields: ['view', 'file'],
    file: {
      ...describeUri(file?.uri),
      name: file?.name || null,
      type: file?.type || null,
    },
  };
}

function describeThrownError(error) {
  const cause = error?.cause;
  return {
    name: error?.name ?? null,
    message: sanitizeText(error?.message),
    string: sanitizeText(error),
    causeName: cause?.name ?? null,
    causeMessage: sanitizeText(cause?.message),
    causeString: cause ? sanitizeText(cause) : null,
  };
}

module.exports = {
  sanitizeText,
  describeUri,
  describeRequestUrl,
  describeFormDataFile,
  describeThrownError,
};
