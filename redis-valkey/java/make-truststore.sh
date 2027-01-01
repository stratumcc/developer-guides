keytool -importcert -noprompt -alias session-cache-ca -storetype PKCS12 \
  -file /etc/myapp/certs/session-cache-ca.crt \
  -keystore /etc/myapp/certs/session-cache-ca.p12 \
  -storepass:env TRUSTSTORE_PASSWORD
