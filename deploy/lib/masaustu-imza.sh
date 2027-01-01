# shellcheck shell=bash
# The key that signs the desktop app's updates (ADR 0035): ECDSA on P-256, made and used with openssl. Sourced by
# masaustu-paket.sh, and by a test of the program, so that what the program checks is what this file makes.

create_private_key() { # FILE, which does not exist yet
  local new
  mkdir -p "$(dirname "$1")"
  new="$(mktemp "$(dirname "$1")/.yeni-XXXXXX")"
  # Under its name only when it is whole: half a key would be taken for one that must not be overwritten.
  if openssl genpkey -algorithm EC -pkeyopt ec_paramgen_curve:P-256 -out "$new"; then
    mv "$new" "$1"
  else
    rm -f "$new"
    return 1
  fi
}

public_half() { # PRIVATE: on standard output
  openssl pkey -in "$1" -pubout | tr -d '\r'
}

same_key() { # PRIVATE PUBLIC: whether the two halves belong together
  local public
  public="$(public_half "$1")"
  [[ -n "$public" && "$public" == "$(openssl pkey -pubin -in "$2" -pubout | tr -d '\r')" ]]
}

sign_feed() { # PRIVATE FEED: writes FEED.sig, over SHA-256 and in DER
  openssl dgst -sha256 -sign "$1" -out "$2.sig" "$2"
}
