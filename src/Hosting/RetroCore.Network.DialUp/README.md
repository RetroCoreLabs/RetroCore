# RetroCore.Network.DialUp

The emulated dial-up internet provider for RetroCore machines.

## What's in here

- `SlipDialUpService`: answers a call from an emulated modem, gives an optional text login, then
  carries the guest's IP packets over SLIP to the built-in NAT. The work is done by the
  `RetroIO.Network.DialUp` and `RetroIO.Network.Nat` packages.

## License

MIT. See the `LICENSE` file in the repository root.
