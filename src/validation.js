// Same limits as the data annotations in Models/Auth/AuthDtos.cs.
const EMAIL_PATTERN = /^[^@\s]+@[^@\s]+\.[^@\s]+$/;

/** Trim + lowercase so client and Supabase Auth agree on email identity. */
export function normalizeAuthEmail(email) {
  if (email == null) return '';
  return String(email).trim().toLowerCase();
}

function validateEmail(email) {
  if (!email) return 'Enter your email address.';
  if (email.length > 254 || !EMAIL_PATTERN.test(email)) return 'Enter a valid email address.';
  return null;
}

export function validateSignUp({ fullName, email, password, confirmPassword }) {
  const errors = {};
  const name = fullName.trim();

  if (!name) errors.fullName = 'Enter your full name.';
  else if (name.length < 2 || name.length > 120) errors.fullName = 'Full name must be between 2 and 120 characters.';

  const emailError = validateEmail(email);
  if (emailError) errors.email = emailError;

  if (!password) errors.password = 'Enter a password.';
  else if (password.length < 8) errors.password = 'Password must be at least 8 characters.';
  else if (password.length > 72) errors.password = 'Password must be at most 72 characters.';

  if (!confirmPassword) errors.confirmPassword = 'Confirm your password.';
  else if (confirmPassword !== password) errors.confirmPassword = 'The passwords do not match.';

  return errors;
}

export function validateSignIn({ email, password }) {
  const errors = {};

  const emailError = validateEmail(email);
  if (emailError) errors.email = emailError;

  if (!password) errors.password = 'Enter your password.';
  else if (password.length > 72) errors.password = 'Password must be at most 72 characters.';

  return errors;
}
