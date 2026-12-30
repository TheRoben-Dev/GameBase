// The optional focus helper. Usage:
//   --pipe NAME     Connect to the Host's pipe and serve focus requests until it closes.
// It has uiAccess, which lets it set the foreground window when Windows refuses the Host. It does nothing else:
// see FocusHelperProtocol for the two requests it understands.
using App.Platform.Windows;

var index = Array.IndexOf(args, "--pipe");
return FocusHelperService.Run(index >= 0 && index + 1 < args.Length ? args[index + 1] : null);
