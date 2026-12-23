import { ACCOUNT_STATUS_PATH, interpretAccountStatus } from '../lib/accountSuspension';
import { request } from './http';

// FR-077 Part 6C2A. Matches Controllers/AccountStatusController.cs: the signed-in account's own status, the one
// endpoint a suspended account may still call. Sends no user id; the server uses the access token.
export async function getAccountStatus(token) {
  return interpretAccountStatus(await request(ACCOUNT_STATUS_PATH, { token }));
}
