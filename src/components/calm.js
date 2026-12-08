import { createContext, useContext } from 'react';
import { StyleSheet } from 'react-native';
import { withPoppins } from '../lib/calmStyles';

// True inside a modern (calm tiles) ScreenShell / StepShell. Shared controls read it so
// they restyle only inside the app; sign-in, sign-up and welcome stay classic.
export const CalmContext = createContext(false);

export function useCalm() {
  return useContext(CalmContext);
}

// StyleSheet.create with Poppins faces for every text style.
export function calmSheet(styles) {
  return StyleSheet.create(withPoppins(styles));
}
