import * as path from 'path';

import type { Command } from 'commander';

import {
  buildOutputDir,
  defaultConfiguration,
  defaultLoaderMode,
  defaultRid,
  runDotnetBuildAsync,
  type LoaderMode,
} from '../build';
import { appConfigForPlatformAsync } from '../appConfig';
import { generateAggregator, hostTargetFramework } from '../codegen/generateAggregator';
import { discoverDotnetManifestAsync, resolveAppRoot } from '../discovery';
import { defaultGenerateOutputDir, findAdapterPackageRoot } from '../paths';
import { stageArtifactsAsync, stageDestination, type StagePlatform } from '../stage';

type LinkPlatform = StagePlatform;

interface LinkCommandOptions {
  projectRoot?: string;
  appRoot?: string;
  mode?: LoaderMode;
  rid?: string;
  configuration?: string;
  platform?: LinkPlatform;
}

const supportedPlatforms = new Set(['macos', 'windows', 'ios', 'android']);
const supportedModes = new Set(['hostfxr', 'nativeaot']);

export function registerLinkCommand(program: Command): void {
  program
    .command('link')
    .description('Resolve, generate, build, and stage .NET-backed Expo modules')
    .requiredOption('--platform <macos|windows|ios|android>', 'Target platform')
    .option('--project-root <dir>', 'App project root (defaults to nearest package.json)')
    .option('--app-root <dir>', 'Destination app root (defaults to resolved app root)')
    .option('--mode <hostfxr|nativeaot>', 'Managed loader mode')
    .option('--configuration <c>', 'MSBuild configuration')
    .option('--rid <rid>', 'Runtime identifier')
    .action(async (options: LinkCommandOptions) => {
      const appRoot = resolveAppRoot(options.projectRoot);
      const destinationAppRoot =
        options.appRoot !== undefined ? path.resolve(options.appRoot) : appRoot;
      const outputDir = defaultGenerateOutputDir(appRoot);
      const adapterPackageRoot = findAdapterPackageRoot(appRoot);
      const platform = resolvePlatform(options.platform);
      const mode = resolveMode(options.mode, platform);
      const configuration = options.configuration ?? defaultConfiguration(mode);
      const rid = options.rid ?? defaultRid(platform, process.arch);
      const csprojPath = path.join(outputDir, 'ExpoDotnetHost.csproj');

      const manifest = await discoverDotnetManifestAsync(appRoot);
      console.log(`Resolved dotnet modules: ${formatCount(manifest.modules.length, 'module')}`);
      // Computed before the build, so a broken app config fails fast and leaves
      // the staging folder unchanged.
      const appConfig = await appConfigForPlatformAsync(platform, appRoot, manifest);

      const generateResult = generateAggregator(manifest, {
        outputDir,
        adapterPackageRoot,
        platform,
      });
      const targetFramework = hostTargetFramework(manifest, platform);
      console.log(
        `Generated dotnet host: wrote ${formatCount(
          generateResult.writtenFiles.length,
          'file'
        )}, skipped ${formatCount(generateResult.skippedFiles.length, 'file')} in ${outputDir}`
      );

      await runDotnetBuildAsync({
        csprojPath,
        mode,
        configuration,
        rid,
        targetFramework,
        adapterPackageRoot: mode === 'nativeaot' ? adapterPackageRoot : undefined,
      });
      console.log(`Built dotnet host: mode ${mode}, configuration ${configuration}`);

      const stageResult = await stageArtifactsAsync({
        platform,
        appRoot: destinationAppRoot,
        mode,
        builtOutputDir: buildOutputDir({ csprojPath, mode, configuration, rid, targetFramework }),
        appConfig,
      });
      const destination = stageDestination(platform, destinationAppRoot);
      console.log(
        `Staged ${formatCount(stageResult.staged.length, 'file')}, skipped ${formatCount(
          stageResult.skipped.length,
          'file'
        )} in ${destination}`
      );
    });
}

export function resolvePlatform(platform: string | undefined): LinkPlatform {
  if (platform === undefined || !supportedPlatforms.has(platform)) {
    throw new Error(
      `[expo-modules-dotnet-autolinking] Unsupported link platform ${platform}. Use macos, windows, ios, or android.`
    );
  }
  return platform as LinkPlatform;
}

function resolveMode(explicitMode: LoaderMode | undefined, platform: LinkPlatform): LoaderMode {
  if (explicitMode !== undefined) {
    if (!supportedModes.has(explicitMode)) {
      throw new Error(
        `[expo-modules-dotnet-autolinking] Unsupported link mode ${explicitMode}. Use hostfxr or nativeaot.`
      );
    }
    return explicitMode;
  }
  return defaultLoaderMode(platform);
}

function formatCount(count: number, noun: string): string {
  return `${count} ${noun}${count === 1 ? '' : 's'}`;
}
