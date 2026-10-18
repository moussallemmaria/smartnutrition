const path = require('path');
const { getDefaultConfig } = require('expo/metro-config');

const config = getDefaultConfig(__dirname);

// The Expo app shares its root with the ASP.NET Core project; keep Metro out of
// the .NET build output and server-only folders.
const ignoredDirs = ['bin', 'obj', '.vs', 'wwwroot', 'Migrations', 'SmartNutrition.Tests'].map(
  (dir) => new RegExp(`^${path.resolve(__dirname, dir).replace(/[\\^$.*+?()[\]{}|/]/g, '\\$&')}[\\\\/].*`)
);

config.resolver.blockList = [].concat(config.resolver.blockList ?? [], ignoredDirs);

module.exports = config;
